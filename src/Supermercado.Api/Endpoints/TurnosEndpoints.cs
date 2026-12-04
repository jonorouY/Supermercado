using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Endpoints;

/// <summary>Apertura y cierre de caja (turnos), con el cuadre del efectivo.</summary>
public static class TurnosEndpoints
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    public static void MapTurnos(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Turnos)
            .WithTags("Turnos de caja")
            .RequiereModulo(Modulo.Caja)
            .RequireAuthorization();

        grupo.MapGet("/actual", Actual);
        grupo.MapPost("/", Abrir).RequiereLicenciaParaCambios();
        grupo.MapPost("/{id:long}/cerrar", Cerrar);
        grupo.MapPost("/{id:long}/observaciones", GuardarObservacion);

        grupo.MapGet("/{id:long}", ObtenerPorId);
        grupo.MapGet("/", Listar).RequireAuthorization(Politicas.Con(Permiso.Reportes));
        grupo.MapGet("/{id:long}/movimientos", Movimientos);
        grupo.MapPost("/{id:long}/movimientos", RegistrarMovimiento).RequireAuthorization(Politicas.Con(Permiso.DineroCaja))
            .RequiereLicenciaParaCambios();
    }

    /// <summary>Retiros, gastos e ingresos del turno, del más reciente al más antiguo.</summary>
    private static async Task<IResult> Movimientos(long id, ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        var turno = await db.Turnos.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (turno is null)
            return Results.NotFound();
        if (turno.UsuarioId != yo.UsuarioId() && !yo.Puede(Permiso.Reportes))
            return Results.Forbid();

        var movimientos = await db.MovimientosCaja.AsNoTracking()
            .Where(m => m.TurnoId == id)
            .OrderByDescending(m => m.Id)
            .Select(m => new MovimientoCajaDto(m.Id, m.TurnoId, m.Tipo, m.Valor, m.Concepto, m.Usuario!.Nombre, m.FechaHora))
            .ToListAsync(ct);
        return Results.Ok(movimientos);
    }

    /// <summary>
    /// Registra un retiro, gasto o ingreso en un turno abierto. Solo administradores (un cajero necesita
    /// que un administrador autorice). Entra en el efectivo esperado del cierre.
    /// </summary>
    private static async Task<IResult> RegistrarMovimiento(long id, RegistrarMovimientoCajaDto datos, ClaimsPrincipal yo,
        PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        // "FOR SHARE": el turno no se puede cerrar mientras se guarda el movimiento (igual que una venta).
        var turno = (await db.Turnos
            .FromSql($"SELECT * FROM turnos_caja WHERE \"Id\" = {id} FOR SHARE")
            .AsNoTracking()
            .ToListAsync(ct)).FirstOrDefault();
        if (turno is null)
            return Results.NotFound();
        if (turno.CerradoEl is not null)
            return Results.Problem(title: "El turno ya se cerró",
                detail: "No se pueden registrar retiros ni gastos en un turno cerrado.", statusCode: StatusCodes.Status409Conflict);

        var movimiento = new MovimientoCaja
        {
            TurnoId = id,
            Tipo = datos.Tipo,
            Valor = datos.Valor,
            Concepto = datos.Concepto.Trim(),
            UsuarioId = yo.UsuarioId(),
            FechaHora = reloj.GetUtcNow(),
        };
        db.MovimientosCaja.Add(movimiento);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        var nombre = await db.Usuarios.Where(u => u.Id == movimiento.UsuarioId).Select(u => u.Nombre).FirstAsync(ct);
        return Results.Created($"{Rutas.Turnos}/{id}/movimientos",
            new MovimientoCajaDto(movimiento.Id, id, movimiento.Tipo, movimiento.Valor, movimiento.Concepto, nombre, movimiento.FechaHora));
    }

    /// <summary>¿Hay un turno abierto en esta caja? ¿El usuario tiene uno abierto en alguna caja?</summary>
    private static async Task<IResult> Actual(int numeroCaja, ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        var usuarioId = yo.UsuarioId();
        var abiertos = await db.Turnos.AsNoTracking()
            .Include(t => t.Usuario)
            .Where(t => t.CerradoEl == null && (t.NumeroCaja == numeroCaja || t.UsuarioId == usuarioId))
            .ToListAsync(ct);

        var deLaCaja = abiertos.FirstOrDefault(t => t.NumeroCaja == numeroCaja);
        var delUsuario = abiertos.FirstOrDefault(t => t.UsuarioId == usuarioId);

        // El último cierre de esta caja, para ofrecer la misma base al abrir el siguiente turno. Si sobró o faltó dinero
        // solo lo ve quien puede ver los cierres (administrador o permiso de reportes) o el mismo cajero de ese turno.
        var cierre = deLaCaja is not null ? null : await db.Turnos.AsNoTracking()
            .Where(t => t.NumeroCaja == numeroCaja && t.CerradoEl != null)
            .OrderByDescending(t => t.CerradoEl)
            .Select(t => new { t.UsuarioId, Cajero = t.Usuario!.Nombre, CerradoEl = t.CerradoEl!.Value, t.BaseInicial, t.Diferencia, t.EfectivoContado })
            .FirstOrDefaultAsync(ct);
        var ultimo = cierre is null ? null : new UltimoCierreDto(cierre.Cajero, cierre.CerradoEl, cierre.BaseInicial,
            cierre.UsuarioId == usuarioId || yo.Puede(Permiso.Reportes) ? cierre.Diferencia : null,
            yo.Puede(Permiso.DefinirBaseInicial) ? cierre.EfectivoContado : null);

        return Results.Ok(new TurnoActualDto(
            deLaCaja is null ? null : ADto(deLaCaja, null, []),
            delUsuario is null ? null : ADto(delUsuario, null, []),
            ultimo));
    }

    private static async Task<IResult> Abrir(AbrirTurnoDto datos, ClaimsPrincipal yo, PosDbContext db, TimeProvider reloj,
        CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var ahora = reloj.GetUtcNow();
        if (datos.BaseInicial > 0 && !yo.Puede(Permiso.DefinirBaseInicial)
            && await VentasEndpoints.AdministradorQueAutorizaAsync(db, datos.TokenAutorizacion, ahora, ct) is null)
            return Results.Problem(title: "Base inicial sin autorización",
                detail: "Para indicar una base mayor que cero, pida autorización de un administrador.",
                statusCode: StatusCodes.Status403Forbidden);

        var usuarioId = yo.UsuarioId();
        var conflicto = await BuscarConflictoAsync(db, datos.NumeroCaja, usuarioId, ct);
        if (conflicto is not null)
            return conflicto;

        var turno = new TurnoCaja
        {
            NumeroCaja = datos.NumeroCaja,
            UsuarioId = usuarioId,
            AbiertoEl = ahora,
            BaseInicial = datos.BaseInicial,
        };
        db.Turnos.Add(turno);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SesionEndpoints.EsRepetido(ex))
        {
            // Otra caja abrió al mismo tiempo: la base de datos no deja dos turnos abiertos.
            db.ChangeTracker.Clear();
            return await BuscarConflictoAsync(db, datos.NumeroCaja, usuarioId, ct)
                ?? Results.Problem(title: "No se pudo abrir el turno", detail: "Intente de nuevo.", statusCode: StatusCodes.Status409Conflict);
        }

        await db.Entry(turno).Reference(t => t.Usuario).LoadAsync(ct);
        return Results.Created($"{Rutas.Turnos}/{turno.Id}", ADto(turno, null, []));
    }

    /// <summary>
    /// Cierra el turno: suma las ventas, calcula cuánto efectivo debería haber y lo compara con lo contado.
    /// Lo puede cerrar el dueño del turno o un administrador.
    /// </summary>
    private static async Task<IResult> Cerrar(long id, CerrarTurnoDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        // "FOR UPDATE" bloquea el turno: si en este momento se está guardando una venta de este turno,
        // el cierre espera a que termine (y la incluye); y las ventas que lleguen después ya no entran.
        var turno = (await db.Turnos
            .FromSql($"SELECT * FROM turnos_caja WHERE \"Id\" = {id} FOR UPDATE")
            .ToListAsync(ct)).FirstOrDefault();
        if (turno is null)
            return Results.NotFound();

        if (turno.CerradoEl is not null)
        {
            return Results.Problem(title: "El turno ya está cerrado",
                detail: "Este turno ya se había cerrado (quizás desde otra caja).", statusCode: StatusCodes.Status409Conflict);
        }

        var usuarioId = yo.UsuarioId();
        if (turno.UsuarioId != usuarioId && !yo.EsAdministrador())
        {
            return Results.Problem(title: "No puede cerrar este turno",
                detail: "Solo el cajero dueño del turno o un administrador pueden cerrarlo.", statusCode: StatusCodes.Status403Forbidden);
        }

        var porMetodo = await TotalesPorMetodoAsync(db, turno.Id, ct);
        // Las ventas anuladas no cuentan en los totales ni en el efectivo esperado; se informan aparte.
        var totales = await db.Ventas.Where(v => v.TurnoId == turno.Id && v.AnuladaEl == null)
            .GroupBy(v => 1)
            .Select(g => new { Cantidad = g.Count(), Total = g.Sum(v => v.Total), Iva = g.Sum(v => v.TotalIva) })
            .FirstOrDefaultAsync(ct);
        var anuladas = await db.Ventas.Where(v => v.TurnoId == turno.Id && v.AnuladaEl != null)
            .GroupBy(v => 1)
            .Select(g => new { Cantidad = g.Count(), Total = g.Sum(v => v.Total) })
            .FirstOrDefaultAsync(ct);
        turno.CantidadAnuladas = anuladas?.Cantidad ?? 0;
        turno.TotalAnulado = anuladas?.Total ?? 0;

        turno.CerradoEl = reloj.GetUtcNow();
        turno.CerradoPorId = usuarioId;
        turno.CantidadVentas = totales?.Cantidad ?? 0;
        turno.TotalVentas = totales?.Total ?? 0;
        turno.TotalIva = totales?.Iva ?? 0;
        turno.VentasEfectivo = porMetodo.Where(m => m.MetodoPago == MetodoPago.Efectivo).Sum(m => m.Total);

        // Retiros, gastos e ingresos de caja.
        var movimientos = await db.MovimientosCaja.Where(m => m.TurnoId == turno.Id)
            .GroupBy(m => m.Tipo)
            .Select(g => new { Tipo = g.Key, Total = g.Sum(m => m.Valor) })
            .ToListAsync(ct);
        turno.TotalIngresos = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Ingreso).Sum(m => m.Total);
        turno.TotalRetiros = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Retiro).Sum(m => m.Total);
        turno.TotalGastos = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Gasto).Sum(m => m.Total);

        // Abonos de clientes a lo que deben: el efectivo suma a la caja; los demás medios se informan.
        turno.TotalAbonos = await db.AbonosCredito.Where(a => a.TurnoId == turno.Id).SumAsync(a => (decimal?)a.Valor, ct) ?? 0;
        turno.AbonosEfectivo = await db.AbonosCredito.Where(a => a.TurnoId == turno.Id && a.MetodoPago == MetodoPago.Efectivo)
            .SumAsync(a => (decimal?)a.Valor, ct) ?? 0;

        turno.EfectivoEsperado = CalculadoraCierre.EfectivoEsperado(turno.BaseInicial, turno.VentasEfectivo,
            turno.TotalIngresos, turno.TotalRetiros, turno.TotalGastos, turno.AbonosEfectivo);
        turno.EfectivoContado = datos.EfectivoContado;
        turno.Diferencia = CalculadoraCierre.Diferencia(datos.EfectivoContado, turno.EfectivoEsperado.Value);
        turno.Observaciones = string.IsNullOrWhiteSpace(datos.Observaciones) ? null : datos.Observaciones.Trim();

        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        return await ObtenerPorId(turno.Id, yo, db, ct);
    }

    /// <summary>
    /// Guarda la observación del cierre (paso 2, ya viendo el resultado).
    /// La cambia quien cerró o el dueño del turno durante la primera hora; un administrador, siempre.
    /// </summary>
    private static async Task<IResult> GuardarObservacion(long id, ObservacionCierreDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var turno = await db.Turnos.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (turno is null)
            return Results.NotFound();
        if (turno.CerradoEl is not { } cerradoEl)
        {
            return Results.Problem(title: "El turno sigue abierto",
                detail: "La observación del cierre se escribe al cerrar el turno.", statusCode: StatusCodes.Status409Conflict);
        }

        if (!yo.EsAdministrador())
        {
            var usuarioId = yo.UsuarioId();
            if (turno.UsuarioId != usuarioId && turno.CerradoPorId != usuarioId)
            {
                return Results.Problem(title: "No puede cambiar este cierre",
                    detail: "Solo quien cerró el turno o un administrador pueden escribir la observación.", statusCode: StatusCodes.Status403Forbidden);
            }
            if (reloj.GetUtcNow() - cerradoEl > ObservacionCierreDto.PlazoCajero)
            {
                return Results.Problem(title: "Ya pasó el plazo",
                    detail: "La observación de un cierre viejo solo la puede cambiar un administrador.", statusCode: StatusCodes.Status403Forbidden);
            }
        }

        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        turno.Observaciones = string.IsNullOrWhiteSpace(datos.Observaciones) ? null : datos.Observaciones.Trim();
        await db.SaveChangesAsync(ct);
        return await ObtenerPorId(turno.Id, yo, db, ct);
    }

    private static async Task<IResult> ObtenerPorId(long id, ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        var turno = await db.Turnos.AsNoTracking()
            .Include(t => t.Usuario)
            .Include(t => t.CerradoPor)
            .FirstOrDefaultAsync(t => t.Id == id, ct);
        if (turno is null)
            return Results.NotFound();

        // Un cajero solo ve sus propios turnos.
        if (turno.UsuarioId != yo.UsuarioId() && !yo.Puede(Permiso.Reportes))
            return Results.Forbid();

        var porMetodo = turno.CerradoEl is null ? [] : await TotalesPorMetodoAsync(db, turno.Id, ct);
        return Results.Ok(ADto(turno, turno.CerradoPor?.Nombre, porMetodo));
    }

    /// <summary>Turnos abiertos ese día (hoy si no se indica), del más reciente al más antiguo. Solo administradores.</summary>
    private static async Task<IResult> Listar(PosDbContext db, TimeProvider reloj, DateOnly? fecha, CancellationToken ct = default)
    {
        var zona = reloj.LocalTimeZone;
        var dia = fecha ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), zona).DateTime);
        var desde = VentasEndpoints.InicioDelDiaUtc(dia, zona);
        var hasta = VentasEndpoints.InicioDelDiaUtc(dia.AddDays(1), zona);

        var turnos = await db.Turnos.AsNoTracking()
            .Include(t => t.Usuario)
            .Include(t => t.CerradoPor)
            .Where(t => t.AbiertoEl >= desde && t.AbiertoEl < hasta)
            .OrderByDescending(t => t.Id)
            .ToListAsync(ct);

        return Results.Ok(turnos.Select(t => ADto(t, t.CerradoPor?.Nombre, [])));
    }

    /// <summary>Devuelve un error si la caja o el usuario ya tienen un turno abierto.</summary>
    private static async Task<IResult?> BuscarConflictoAsync(PosDbContext db, int numeroCaja, int usuarioId, CancellationToken ct)
    {
        var abiertos = await db.Turnos.AsNoTracking()
            .Include(t => t.Usuario)
            .Where(t => t.CerradoEl == null && (t.NumeroCaja == numeroCaja || t.UsuarioId == usuarioId))
            .ToListAsync(ct);

        if (abiertos.FirstOrDefault(t => t.UsuarioId == usuarioId) is { } propio)
        {
            return Results.Problem(title: "Ya tiene un turno abierto",
                detail: propio.NumeroCaja == numeroCaja
                    ? "Ya tiene un turno abierto en esta caja."
                    : $"Ya tiene un turno abierto en la caja {propio.NumeroCaja}. Ciérrelo antes de abrir otro.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (abiertos.FirstOrDefault(t => t.NumeroCaja == numeroCaja) is { } ajeno)
        {
            return Results.Problem(title: "La caja está ocupada",
                detail: string.Create(Colombia,
                    $"La caja {numeroCaja} tiene un turno abierto de {ajeno.Usuario?.Nombre} desde el {ajeno.AbiertoEl.ToLocalTime():dd/MM/yyyy HH:mm}. ") +
                    "Ese cajero o un administrador deben cerrarlo primero.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return null;
    }

    /// <summary>
    /// Cuánto entró por cada medio de pago en el turno. Una venta con pago mixto cuenta en cada medio
    /// que usó, con la parte que se pagó con él.
    /// </summary>
    private static async Task<List<TotalPorMetodoPagoDto>> TotalesPorMetodoAsync(PosDbContext db, long turnoId, CancellationToken ct)
    {
        var filas = await db.Ventas.AsNoTracking()
            .Where(v => v.TurnoId == turnoId && v.AnuladaEl == null)
            .SelectMany(v => v.Pagos)
            .GroupBy(p => p.MetodoPago)
            .Select(g => new { MetodoPago = g.Key, Cantidad = g.Select(p => p.VentaId).Distinct().Count(), Total = g.Sum(p => p.Valor) })
            .ToListAsync(ct);
        return filas.Select(f => new TotalPorMetodoPagoDto(f.MetodoPago, f.Cantidad, f.Total))
            .OrderBy(f => f.MetodoPago)
            .ToList();
    }

    /// <summary>
    /// Mientras el turno está abierto no se envían los totales ni el cuadre: el cajero cuenta el dinero
    /// sin saber cuánto debería haber.
    /// </summary>
    private static TurnoDto ADto(TurnoCaja t, string? cerradoPor, IReadOnlyList<TotalPorMetodoPagoDto> porMetodo) => new(
        t.Id,
        t.NumeroCaja,
        t.UsuarioId,
        t.Usuario?.Nombre ?? "",
        t.AbiertoEl,
        t.BaseInicial,
        t.CerradoEl,
        cerradoPor,
        t.CantidadVentas,
        t.TotalVentas,
        t.TotalIva,
        porMetodo,
        t.EfectivoEsperado,
        t.EfectivoContado,
        t.Diferencia,
        t.Observaciones,
        t.CantidadAnuladas,
        t.TotalAnulado,
        t.TotalIngresos,
        t.TotalRetiros,
        t.TotalGastos,
        t.TotalAbonos,
        t.AbonosEfectivo);
}
