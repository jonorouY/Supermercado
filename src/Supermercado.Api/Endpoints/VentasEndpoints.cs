using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Endpoints;

/// <summary>Registrar y consultar ventas.</summary>
public static class VentasEndpoints
{
    private const int MaximoEnListado = 500;

    /// <summary>Para que los valores en los mensajes salgan como en Colombia: 2.800, no 2,800.</summary>
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    public static void MapVentas(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Ventas)
            .WithTags("Ventas")
            .RequiereModulo(Modulo.Ventas)
            .RequireAuthorization();

        grupo.MapPost("/", Registrar);
        grupo.MapGet("/{id:long}", ObtenerPorId);
        grupo.MapGet("/", Listar);
        grupo.MapPost("/{id:long}/anular", Anular).RequireAuthorization(Politicas.Con(Permiso.AnularVentas))
            .RequiereLicenciaParaCambios();
    }

    /// <summary>
    /// Anula una venta: deja de contar en el cierre de caja y los productos vuelven al inventario.
    /// Solo ventas de un turno que siga abierto (un cierre ya hecho no se cambia). Solo administradores.
    /// </summary>
    private static async Task<IResult> Anular(long id, AnularVentaDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        // "FOR UPDATE": si dos administradores anulan la misma venta a la vez, el segundo espera y ve que ya está anulada.
        var venta = (await db.Ventas
            .FromSql($"SELECT * FROM ventas WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (venta is null)
            return Results.NotFound();

        if (venta.AnuladaEl is not null)
            return Results.Problem(title: "La venta ya está anulada",
                detail: $"La venta #{id} ya se había anulado.", statusCode: StatusCodes.Status409Conflict);

        // El turno debe seguir abierto; "FOR SHARE" impide que se cierre mientras se anula.
        var turnoAbierto = venta.TurnoId is { } turnoId && (await db.Turnos
            .FromSql($"SELECT * FROM turnos_caja WHERE \"Id\" = {turnoId} AND \"CerradoEl\" IS NULL FOR SHARE")
            .AsNoTracking()
            .ToListAsync(ct)).Count > 0;
        if (!turnoAbierto)
            return Results.Problem(title: "El turno ya se cerró",
                detail: $"La venta #{id} es de un turno que ya se cerró y cuadró: no se puede anular.",
                statusCode: StatusCodes.Status409Conflict);

        await db.Entry(venta).Collection(v => v.Detalles).LoadAsync(ct);
        await db.Entry(venta).Collection(v => v.Pagos).LoadAsync(ct);
        await db.Entry(venta).Reference(v => v.Cliente).LoadAsync(ct);

        // Si se fió y el cliente ya abonó, anularla lo dejaría con saldo a favor (un dinero que recibió la caja y que no
        // queda registrado en ningún lado): no se deja. El bloqueo evita que entre tanto llegue otro abono.
        var fiado = venta.Pagos.Where(p => p.MetodoPago == MetodoPago.Credito).Sum(p => p.Valor);
        if (fiado > 0 && venta.ClienteId is { } clienteId)
        {
            await ClientesEndpoints.BloquearAsync(db, clienteId, ct);
            var saldo = await ClientesEndpoints.SaldoAsync(db, clienteId, ct);
            if (saldo - fiado < 0)
                return Results.Problem(title: "El cliente ya abonó a esta venta",
                    detail: $"{venta.Cliente?.Nombre} ya pagó parte de lo que se le fió: si se anula esta venta quedaría con " +
                            $"{(fiado - saldo).ToString("C0", Colombia)} a su favor. No se puede anular; si hay que devolver algo, hágalo con un retiro de caja.",
                    statusCode: StatusCodes.Status409Conflict);
        }

        var ahora = reloj.GetUtcNow();
        var usuarioId = yo.UsuarioId();
        var motivo = datos.Motivo.Trim();
        venta.AnuladaEl = ahora;
        venta.AnuladaPorId = usuarioId;
        venta.MotivoAnulacion = motivo;

        // Los productos vuelven al inventario (en orden de Id, igual que al vender, para no bloquearse).
        foreach (var grupo in venta.Detalles.Where(d => d.ProductoId.HasValue).GroupBy(d => d.ProductoId!.Value).OrderBy(g => g.Key))
        {
            var cantidad = grupo.Sum(d => d.Cantidad);
            await Inventario.SumarStockAsync(db, grupo.Key, cantidad, ahora, ct);
            db.MovimientosInventario.Add(new MovimientoInventario
            {
                ProductoId = grupo.Key,
                Tipo = TipoMovimiento.Anulacion,
                Cantidad = cantidad,
                VentaId = venta.Id,
                UsuarioId = usuarioId,
                Nota = motivo.Length <= AjusteStockDto.MaximoNota ? motivo : motivo[..AjusteStockDto.MaximoNota],
                FechaHora = ahora,
            });
        }

        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        venta.Detalles = [.. venta.Detalles.OrderBy(d => d.Id)];
        venta.Pagos = [.. venta.Pagos.OrderBy(p => p.Id)];
        return Results.Ok(ADto(venta));
    }

    /// <summary>
    /// Guarda una venta y descuenta el inventario, todo junto: o se guarda todo, o no se guarda nada.
    /// La venta queda a nombre del cajero que ingresó y dentro de su turno abierto.
    /// </summary>
    private static async Task<IResult> Registrar(RegistrarVentaDto datos, ClaimsPrincipal yo, PosDbContext db,
        ServicioLicencia licencia, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var tienePermiso = yo.Puede(Permiso.Descuentos);
        int? autorizadorId = null;
        if (!tienePermiso && datos.Lineas.Any(l => l.Comun is not null))
        {
            autorizadorId = await AdministradorQueAutorizaAsync(db, datos.TokenAutorizacion, reloj.GetUtcNow(), ct);
            if (autorizadorId is null)
                return ComunSinAutorizacion();
        }

        // ¿La caja ya había enviado esta venta (por ejemplo, se cortó la red antes de recibir respuesta)?
        var yaGuardada = await BuscarPorOperacionAsync(db, datos.IdOperacion, ct);
        if (yaGuardada is not null)
            return Results.Ok(ADto(yaGuardada));

        // La venta debe entrar en un turno abierto del cajero, en esta caja.
        var usuarioId = yo.UsuarioId();
        var turnoAbierto = await db.Turnos.AsNoTracking()
            .FirstOrDefaultAsync(t => t.UsuarioId == usuarioId && t.CerradoEl == null, ct);
        var sinTurno = RevisarTurno(turnoAbierto, datos.NumeroCaja);
        if (sinTurno is not null)
            return sinTurno;

        // Los precios se leen de la base de datos; nunca se confía en los que manda la caja.
        var ids = datos.Lineas.Where(l => l.Comun is null).Select(l => l.ProductoId).Distinct().ToList();
        var productos = await db.Productos.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        var problemas = new List<string>();
        foreach (var id in ids)
        {
            if (!productos.TryGetValue(id, out var p))
                problemas.Add($"El producto {id} no existe.");
            else if (!p.Activo)
                problemas.Add($"El producto '{p.Nombre}' está desactivado y no se puede vender.");
            else if (p.PrecioVenta <= 0)
                problemas.Add($"El producto '{p.Nombre}' no tiene precio ($0). Póngaselo en F8 antes de venderlo.");
        }
        if (problemas.Count > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(datos.Lineas)] = [.. problemas] });

        // El cliente (opcional) debe existir.
        Cliente? cliente = null;
        if (datos.ClienteId is { } clienteId)
        {
            cliente = await db.Clientes.FirstOrDefaultAsync(c => c.Id == clienteId, ct);
            if (cliente is null)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(datos.ClienteId)] = ["El cliente de la venta ya no existe. Escójalo otra vez (Ctrl+L)."],
                });
        }

        var (estadoLicencia, ahora) = await licencia.ObservarAsync(db, ct);
        if (RequiereModuloExtensions.ErrorOperacion(estadoLicencia) is { } rechazo)
            return rechazo;
        var venta = new Venta
        {
            IdOperacion = datos.IdOperacion,
            FechaHora = ahora,
            NumeroCaja = datos.NumeroCaja,
            UsuarioId = usuarioId,
            TurnoId = turnoAbierto!.Id,
            Cliente = cliente,
        };

        // Tope de descuento del cajero: por encima de él, un administrador debe autorizar.
        // Y si el negocio cobra IVA: si no (no responsable de IVA), la venta se guarda sin IVA.
        var negocio = await db.DatosNegocio.AsNoTracking()
            .Where(d => d.Id == DatosNegocio.IdUnico)
            .Select(d => new { d.DescuentoMaximoCajero, d.CobraIva })
            .FirstOrDefaultAsync(ct);
        var topeDescuento = negocio?.DescuentoMaximoCajero ?? DatosNegocioDto.DescuentoMaximoPorDefecto;
        var cobraIva = negocio?.CobraIva ?? true;
        var pasaDelTope = false;

        foreach (var linea in datos.Lineas)
        {
            var producto = productos.GetValueOrDefault(linea.ProductoId);
            var nombre = linea.Comun?.Nombre ?? producto!.Nombre;
            var precio = linea.Comun?.Precio ?? producto!.PrecioVenta;
            var sinDescuento = CalculadoraVenta.ValorSinDescuento(precio, linea.Cantidad);
            if (linea.Descuento is { Tipo: TipoDescuento.Valor } enPesos && enPesos.Valor > sinDescuento)
                problemas.Add(string.Create(Colombia,
                    $"El descuento de '{nombre}' (${enPesos.Valor:N0}) es mayor que lo que vale (${sinDescuento:N0})."));

            var descuento = CalculadoraVenta.CalcularDescuento(sinDescuento, linea.Descuento);
            if (CalculadoraVenta.PorcentajeDescontado(sinDescuento, descuento) > topeDescuento)
                pasaDelTope = true;

            var porcentajeIva = cobraIva ? linea.Comun?.PorcentajeIva ?? producto!.PorcentajeIva : 0m;
            var valores = CalculadoraVenta.CalcularLinea(precio, linea.Cantidad, porcentajeIva, descuento);
            venta.Detalles.Add(new VentaDetalle
            {
                ProductoId = producto?.Id,
                CodigoBarras = producto?.CodigoBarras ?? "",
                Nombre = nombre,
                Cantidad = linea.Cantidad,
                PrecioUnitario = precio,
                CostoUnitario = producto?.Costo,
                PorcentajeIva = porcentajeIva,
                Descuento = descuento,
                PorcentajeDescuento = descuento > 0 && linea.Descuento?.Tipo == TipoDescuento.Porcentaje
                    ? linea.Descuento.Valor
                    : null,
                Base = valores.Base,
                Iva = valores.Iva,
                Total = valores.Total,
            });
        }
        if (problemas.Count > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(datos.Lineas)] = [.. problemas] });

        // Un cajero que pasó del tope necesita la sesión de un administrador que lo autorice.
        if (pasaDelTope && !tienePermiso)
        {
            autorizadorId ??= await AdministradorQueAutorizaAsync(db, datos.TokenAutorizacion, reloj.GetUtcNow(), ct);
            if (autorizadorId is null)
                return Results.Problem(title: Problemas.DescuentoSinAutorizacion,
                    detail: string.Create(Colombia, $"Hay descuentos de más del {topeDescuento:0.##} %. ") +
                            "Un administrador debe autorizarlos con su usuario y contraseña.",
                    statusCode: StatusCodes.Status409Conflict);
            venta.DescuentoAutorizadoPorId = autorizadorId;
        }
        else if (pasaDelTope && !yo.EsAdministrador())
        {
            // Un cajero con el permiso de descuentos se autoriza a sí mismo: queda registrado que pasó del tope.
            venta.DescuentoAutorizadoPorId = yo.UsuarioId();
        }

        venta.Subtotal = venta.Detalles.Sum(d => d.Base);
        venta.TotalIva = venta.Detalles.Sum(d => d.Iva);
        venta.Total = venta.Detalles.Sum(d => d.Total);

        if (venta.Total <= 0)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(datos.Lineas)] = ["La venta está en $0 (todo con descuento del 100 %). No se puede registrar una venta sin valor."],
            });

        if (venta.Total != datos.TotalEsperado)
        {
            return Results.Problem(
                title: Problemas.PreciosCambiaron,
                detail: string.Create(Colombia, $"El total de la venta ahora es ${venta.Total:N0} y la caja mostraba ${datos.TotalEsperado:N0}. ") +
                        "Algún precio se modificó mientras se hacía la venta. Revise el total antes de cobrar.",
                statusCode: StatusCodes.Status409Conflict);
        }

        // Reparte lo que entregó el cliente entre los medios de pago y calcula el cambio (solo en efectivo).
        var pagos = CalculadoraPagos.Calcular(venta.Total, datos.Pagos);
        if (!pagos.EsValido)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(datos.Pagos)] = [pagos.Error!] });

        venta.MetodoPago = pagos.Metodo;
        venta.Recibido = pagos.Recibido;
        venta.Cambio = pagos.Cambio;
        venta.Pagos = pagos.Aplicados
            .Select(p => new VentaPago
            {
                MetodoPago = p.MetodoPago,
                Valor = p.Valor,
                Referencia = string.IsNullOrWhiteSpace(p.Referencia) ? null : p.Referencia.Trim(),
            })
            .ToList();

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // "FOR SHARE" frena un cierre de caja que llegue justo ahora hasta que esta venta termine
            // de guardarse; y si el turno se cerró hace un instante, la venta no entra en él.
            var turnoBloqueado = (await db.Turnos
                .FromSql($"SELECT * FROM turnos_caja WHERE \"Id\" = {turnoAbierto.Id} AND \"CerradoEl\" IS NULL FOR SHARE")
                .AsNoTracking()
                .ToListAsync(ct)).FirstOrDefault();
            if (turnoBloqueado is null)
            {
                await transaccion.RollbackAsync(CancellationToken.None);
                return RevisarTurno(null, datos.NumeroCaja)!;
            }

            // Fiado: si con esta venta el cliente pasa de su cupo, un administrador debe autorizarlo. El cliente se
            // bloquea para que dos cajas fiándole al mismo tiempo no se salten el cupo.
            var credito = venta.Pagos.Where(p => p.MetodoPago == MetodoPago.Credito).Sum(p => p.Valor);
            if (credito > 0 && cliente is not null)
            {
                await ClientesEndpoints.BloquearAsync(db, cliente.Id, ct);
                var saldo = await ClientesEndpoints.SaldoAsync(db, cliente.Id, ct);
                if (saldo + credito > cliente.CupoCredito && !yo.Puede(Permiso.Fiar))
                {
                    var adminId = await AdministradorQueAutorizaAsync(db, datos.TokenAutorizacion, reloj.GetUtcNow(), ct);
                    if (adminId is null)
                    {
                        await transaccion.RollbackAsync(CancellationToken.None);
                        return Results.Problem(title: Problemas.CreditoSinAutorizacion,
                            detail: string.Create(Colombia,
                                $"{cliente.Nombre} debe ${saldo:N0} y su cupo es ${cliente.CupoCredito:N0}: con esta venta quedaría " +
                                $"debiendo ${saldo + credito:N0}. Un administrador debe autorizarlo con su usuario y contraseña."),
                            statusCode: StatusCodes.Status409Conflict);
                    }
                    venta.CreditoAutorizadoPorId = adminId;
                }
                else if (saldo + credito > cliente.CupoCredito && !yo.EsAdministrador())
                {
                    // Un cajero con el permiso de fiar se autoriza a sí mismo: queda registrado que pasó del cupo.
                    venta.CreditoAutorizadoPorId = yo.UsuarioId();
                }
            }

            db.Ventas.Add(venta);
            await db.SaveChangesAsync(ct);

            // Descuenta el inventario directamente en la base de datos ("Stock = Stock - cantidad"),
            // así dos cajas vendiendo el mismo producto al mismo tiempo no se pisan.
            // Se recorre en orden de Id para que dos ventas simultáneas no se bloqueen entre sí.
            // El stock puede quedar negativo: es mejor vender y luego corregir el inventario
            // que dejar al cliente esperando en la fila.
            var cantidadesPorProducto = datos.Lineas
                .Where(l => l.Comun is null)
                .GroupBy(l => l.ProductoId)
                .Select(g => (ProductoId: g.Key, Cantidad: g.Sum(l => l.Cantidad)))
                .OrderBy(x => x.ProductoId);

            foreach (var (productoId, cantidad) in cantidadesPorProducto)
            {
                await Inventario.SumarStockAsync(db, productoId, -cantidad, ahora, ct);

                // Queda en el historial del producto, ligado a esta venta.
                db.MovimientosInventario.Add(new MovimientoInventario
                {
                    ProductoId = productoId,
                    Tipo = TipoMovimiento.Venta,
                    Cantidad = -cantidad,
                    VentaId = venta.Id,
                    UsuarioId = usuarioId,
                    FechaHora = ahora,
                });
            }
            await db.SaveChangesAsync(ct);

            await transaccion.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // La misma venta llegó dos veces casi al mismo tiempo: la otra ya quedó guardada.
            await transaccion.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            var existente = await BuscarPorOperacionAsync(db, datos.IdOperacion, ct);
            if (existente is not null)
                return Results.Ok(ADto(existente));
            throw;
        }

        return Results.Created($"{Rutas.Ventas}/{venta.Id}", ADto(venta));
    }

    private static async Task<IResult> ObtenerPorId(long id, PosDbContext db, CancellationToken ct)
    {
        var venta = await db.Ventas.AsNoTracking()
            .Include(v => v.Detalles.OrderBy(d => d.Id))
            .Include(v => v.Pagos.OrderBy(p => p.Id))
            .Include(v => v.Cliente)
            .FirstOrDefaultAsync(v => v.Id == id, ct);
        return venta is null ? Results.NotFound() : Results.Ok(ADto(venta));
    }

    /// <summary>
    /// Ventas de un día (hoy si no se indica), de la más reciente a la más antigua.
    /// Se puede filtrar por número de caja. Con turnoId trae las ventas de ese turno (de cualquier día).
    /// </summary>
    private static async Task<IResult> Listar(PosDbContext db, TimeProvider reloj, DateOnly? fecha, int? numeroCaja,
        long? turnoId, CancellationToken ct = default)
    {
        if (turnoId is not null)
        {
            var delTurno = await db.Ventas.AsNoTracking()
                .Where(v => v.TurnoId == turnoId)
                .OrderByDescending(v => v.Id)
                .Take(MaximoEnListado)
                .Select(v => new VentaResumenDto(v.Id, v.FechaHora, v.NumeroCaja, v.Total, v.MetodoPago, v.Detalles.Count,
                    v.AnuladaEl != null, v.Pagos.Select(p => new PagoDto(p.MetodoPago, p.Valor, null)).ToList()))
                .ToListAsync(ct);
            return Results.Ok(delTurno);
        }

        // El "día" se toma con la hora del PC servidor (Colombia), no la hora UTC.
        var zona = reloj.LocalTimeZone;
        var dia = fecha ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), zona).DateTime);
        var desde = InicioDelDiaUtc(dia, zona);
        var hasta = InicioDelDiaUtc(dia.AddDays(1), zona);

        var consulta = db.Ventas.AsNoTracking().Where(v => v.FechaHora >= desde && v.FechaHora < hasta);
        if (numeroCaja is not null)
            consulta = consulta.Where(v => v.NumeroCaja == numeroCaja);

        var ventas = await consulta
            .OrderByDescending(v => v.Id)
            .Take(MaximoEnListado)
            .Select(v => new VentaResumenDto(v.Id, v.FechaHora, v.NumeroCaja, v.Total, v.MetodoPago, v.Detalles.Count,
                v.AnuladaEl != null, v.Pagos.Select(p => new PagoDto(p.MetodoPago, p.Valor, null)).ToList()))
            .ToListAsync(ct);

        return Results.Ok(ventas);
    }

    /// <summary>Error para mostrar en la caja si el cajero no tiene un turno abierto en esa caja (null si todo bien).</summary>
    internal static IResult? RevisarTurno(TurnoCaja? turno, int numeroCaja)
    {
        if (turno is null)
            return Results.Problem(title: Problemas.SinTurno,
                detail: "Su turno de caja no está abierto (quizás se cerró). Ingrese de nuevo y abra un turno para poder vender.",
                statusCode: StatusCodes.Status409Conflict);

        if (turno.NumeroCaja != numeroCaja)
            return Results.Problem(title: "Turno en otra caja",
                detail: $"Su turno abierto es de la caja {turno.NumeroCaja}, no de la caja {numeroCaja}.",
                statusCode: StatusCodes.Status409Conflict);

        return null;
    }

    public static DateTimeOffset InicioDelDiaUtc(DateOnly dia, TimeZoneInfo zona)
    {
        var local = dia.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zona), TimeSpan.Zero);
    }

    internal static IResult ComunSinAutorizacion() => Results.Problem(title: Problemas.ComunSinAutorizacion,
        detail: "Un administrador debe autorizar los productos comunes con su usuario y contraseña.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Id del administrador dueño de la sesión <paramref name="token"/>, si la sesión sigue vigente y el usuario es un
    /// administrador activo sin contraseña temporal pendiente. Null si no sirve para autorizar.
    /// </summary>
    internal static async Task<int?> AdministradorQueAutorizaAsync(PosDbContext db, string? token, DateTimeOffset ahora,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        var huella = Tokens.Huella(token.Trim());
        return await db.Sesiones.AsNoTracking()
            .Where(s => s.TokenHash == huella && s.ExpiraEl > ahora)
            .Where(s => s.Usuario!.Activo && s.Usuario.Rol == Rol.Administrador && !s.Usuario.DebeCambiarClave)
            .Select(s => (int?)s.UsuarioId)
            .FirstOrDefaultAsync(ct);
    }

    private static Task<Venta?> BuscarPorOperacionAsync(PosDbContext db, Guid idOperacion, CancellationToken ct) =>
        db.Ventas.AsNoTracking()
            .Include(v => v.Detalles.OrderBy(d => d.Id))
            .Include(v => v.Pagos.OrderBy(p => p.Id))
            .Include(v => v.Cliente)
            .FirstOrDefaultAsync(v => v.IdOperacion == idOperacion, ct);

    private static VentaDto ADto(Venta v) => new(
        v.Id,
        v.FechaHora,
        v.NumeroCaja,
        v.Subtotal,
        v.TotalIva,
        v.Total,
        v.MetodoPago,
        v.Recibido,
        v.Cambio,
        v.Pagos.Select(p => new PagoDto(p.MetodoPago, p.Valor, p.Referencia)).ToList(),
        v.Detalles
            .Select(d => new DetalleVentaDto(d.ProductoId ?? 0, d.CodigoBarras, d.Nombre, d.Cantidad, d.PrecioUnitario,
                d.PorcentajeIva, d.Base, d.Iva, d.Total, d.Descuento, d.PorcentajeDescuento))
            .ToList(),
        CalculadoraVenta.DesglosarIva(v.Detalles.Select(d => (d.PorcentajeIva, new ValoresLinea(d.Total, d.Base, d.Iva)))),
        v.AnuladaEl,
        v.MotivoAnulacion,
        v.Cliente is { } c ? new ClienteVentaDto(c.Id, c.TipoDocumento, c.NumeroDocumento, c.Nombre) : null);
}
