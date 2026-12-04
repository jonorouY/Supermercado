using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Endpoints;

/// <summary>
/// Clientes: los cajeros los buscan, crean y corrigen al cobrar; solo un administrador los elimina
/// (y solo si no tienen ventas).
/// </summary>
public static class ClientesEndpoints
{
    private const int MaximoEnListado = 100;
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    public static void MapClientes(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Clientes).WithTags("Clientes").RequireAuthorization().RequiereLicenciaParaCambios();
        grupo.MapGet("/", Listar);
        grupo.MapGet("/{id:int}", ObtenerPorId);
        grupo.MapPost("/", Crear);
        grupo.MapPut("/{id:int}", Actualizar);
        grupo.MapDelete("/{id:int}", Eliminar).RequireAuthorization(Politicas.Administrador);
        grupo.MapGet("/{id:int}/credito", EstadoCredito);
        grupo.MapPost("/{id:int}/abonos", RegistrarAbono);
    }

    /// <summary>Un cliente con lo que debe (fiado en ventas no anuladas menos abonos).</summary>
    private sealed class ClienteConSaldo
    {
        public required Cliente Cliente { get; init; }
        public decimal Fiado { get; init; }
        public decimal Abonos { get; init; }
    }

    /// <summary>Los clientes de la consulta con lo que debe cada uno, calculado en la base de datos.</summary>
    private static IQueryable<ClienteConSaldo> ConSaldo(PosDbContext db, IQueryable<Cliente> clientes) =>
        clientes.Select(c => new ClienteConSaldo
        {
            Cliente = c,
            Fiado = db.Ventas.Where(v => v.ClienteId == c.Id && v.AnuladaEl == null)
                .SelectMany(v => v.Pagos)
                .Where(p => p.MetodoPago == MetodoPago.Credito)
                .Sum(p => (decimal?)p.Valor) ?? 0,
            Abonos = db.AbonosCredito.Where(a => a.ClienteId == c.Id).Sum(a => (decimal?)a.Valor) ?? 0,
        });

    /// <summary>Lo que debe hoy un cliente.</summary>
    internal static async Task<decimal> SaldoAsync(PosDbContext db, int clienteId, CancellationToken ct)
    {
        var fiado = await db.Ventas.Where(v => v.ClienteId == clienteId && v.AnuladaEl == null)
            .SelectMany(v => v.Pagos)
            .Where(p => p.MetodoPago == MetodoPago.Credito)
            .SumAsync(p => (decimal?)p.Valor, ct) ?? 0;
        var abonos = await db.AbonosCredito.Where(a => a.ClienteId == clienteId).SumAsync(a => (decimal?)a.Valor, ct) ?? 0;
        return fiado - abonos;
    }

    /// <summary>
    /// Bloquea la fila del cliente hasta que termine la transacción: así dos cajas fiando o recibiendo abonos del mismo
    /// cliente al mismo tiempo no se saltan el cupo ni dejan abonar de más. Null si el cliente no existe.
    /// </summary>
    internal static async Task<Cliente?> BloquearAsync(PosDbContext db, int clienteId, CancellationToken ct) =>
        (await db.Clientes.FromSql($"SELECT * FROM clientes WHERE \"Id\" = {clienteId} FOR UPDATE").ToListAsync(ct))
        .FirstOrDefault();

    /// <summary>
    /// Busca por nombre o número de documento (sin puntos). Sin búsqueda, los más recientes.
    /// Con <paramref name="conDeuda"/>, solo los que deben algo (los que más deben primero).
    /// </summary>
    private static async Task<IResult> Listar(PosDbContext db, string? buscar, bool? conDeuda, CancellationToken ct)
    {
        var consulta = db.Clientes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = Busqueda.Patron(buscar);
            var documento = $"%{GuardarClienteDto.LimpiarDocumento(buscar)}%";
            consulta = consulta.Where(c => EF.Functions.Like(PosDbContext.SinTildes(c.Nombre), texto) || EF.Functions.ILike(c.NumeroDocumento, documento));
        }

        var conSaldo = ConSaldo(db, consulta);
        conSaldo = conDeuda == true
            ? conSaldo.Where(x => x.Fiado - x.Abonos > 0).OrderByDescending(x => x.Fiado - x.Abonos)
            : !string.IsNullOrWhiteSpace(buscar)
                ? conSaldo.OrderBy(x => x.Cliente.Nombre)
                : conSaldo.OrderByDescending(x => x.Cliente.Id);

        var clientes = await conSaldo.Take(MaximoEnListado).ToListAsync(ct);
        return Results.Ok(clientes.Select(x => ADto(x.Cliente, x.Fiado - x.Abonos)).ToList());
    }

    private static async Task<IResult> ObtenerPorId(int id, PosDbContext db, CancellationToken ct)
    {
        var cliente = await ConSaldo(db, db.Clientes.AsNoTracking().Where(c => c.Id == id)).FirstOrDefaultAsync(ct);
        return cliente is null ? Results.NotFound() : Results.Ok(ADto(cliente.Cliente, cliente.Fiado - cliente.Abonos));
    }

    /// <summary>Lo que debe el cliente, su cupo y sus fiados y abonos (del más reciente al más antiguo).</summary>
    private static async Task<IResult> EstadoCredito(int id, PosDbContext db, CancellationToken ct)
    {
        var cliente = await db.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cliente is null)
            return Results.NotFound();

        var fiados = await db.Ventas.AsNoTracking()
            .Where(v => v.ClienteId == id)
            .SelectMany(v => v.Pagos.Where(p => p.MetodoPago == MetodoPago.Credito), (v, p) => new
            {
                v.FechaHora,
                p.Valor,
                VentaId = v.Id,
                Usuario = db.Usuarios.Where(u => u.Id == v.UsuarioId).Select(u => u.Nombre).FirstOrDefault(),
                Anulada = v.AnuladaEl != null,
            })
            .ToListAsync(ct);
        var abonos = await db.AbonosCredito.AsNoTracking()
            .Where(a => a.ClienteId == id)
            .Select(a => new { a.FechaHora, a.Valor, a.MetodoPago, Usuario = a.Usuario!.Nombre, a.Nota })
            .ToListAsync(ct);

        var movimientos = fiados
            .Select(f => new MovimientoCreditoDto(f.FechaHora, f.Valor, f.VentaId, null, f.Usuario, null, f.Anulada))
            .Concat(abonos.Select(a => new MovimientoCreditoDto(a.FechaHora, -a.Valor, null, a.MetodoPago, a.Usuario, a.Nota)))
            .OrderByDescending(m => m.FechaHora)
            .ToList();
        var saldo = fiados.Where(f => !f.Anulada).Sum(f => f.Valor) - abonos.Sum(a => a.Valor);
        return Results.Ok(new EstadoCreditoDto(cliente.Id, cliente.Nombre, saldo, cliente.CupoCredito, movimientos));
    }

    /// <summary>
    /// El cliente paga parte o todo lo que debe. Entra en el turno abierto del cajero en esa caja (el efectivo suma en
    /// el cierre). No se puede abonar más de lo que debe.
    /// </summary>
    private static async Task<IResult> RegistrarAbono(int id, RegistrarAbonoDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var usuarioId = yo.UsuarioId();
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        // Igual que una venta: el turno no se puede cerrar mientras se guarda el abono.
        var turno = (await db.Turnos
            .FromSql($"SELECT * FROM turnos_caja WHERE \"UsuarioId\" = {usuarioId} AND \"CerradoEl\" IS NULL FOR SHARE")
            .AsNoTracking()
            .ToListAsync(ct)).FirstOrDefault();
        if (VentasEndpoints.RevisarTurno(turno, datos.NumeroCaja) is { } sinTurno)
            return sinTurno;

        var cliente = await BloquearAsync(db, id, ct);
        if (cliente is null)
            return Results.NotFound();

        var saldo = await SaldoAsync(db, id, ct);
        if (saldo <= 0)
            return Results.Problem(title: "El cliente no debe nada",
                detail: $"{cliente.Nombre} no tiene saldo pendiente.", statusCode: StatusCodes.Status409Conflict);
        if (datos.Valor > saldo)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(datos.Valor)] = [string.Create(Colombia, $"{cliente.Nombre} debe ${saldo:N0}. No puede abonar más de eso.")],
            });

        db.AbonosCredito.Add(new AbonoCredito
        {
            ClienteId = id,
            Valor = datos.Valor,
            MetodoPago = datos.MetodoPago,
            Nota = string.IsNullOrWhiteSpace(datos.Nota) ? null : datos.Nota.Trim(),
            TurnoId = turno!.Id,
            UsuarioId = usuarioId,
            FechaHora = reloj.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        return await EstadoCredito(id, db, ct);
    }

    /// <summary>El cupo de crédito solo lo cambia un administrador (un cajero puede crear y corregir los demás datos).</summary>
    private static IResult? RevisarCupo(GuardarClienteDto datos, decimal cupoActual, ClaimsPrincipal yo) =>
        datos.CupoCredito is { } cupo && cupo != cupoActual && !yo.Puede(Permiso.Fiar)
            ? Results.Problem(title: "Solo un administrador cambia el cupo",
                detail: "El cupo de crédito (hasta cuánto se le fía) solo lo puede cambiar un administrador.",
                statusCode: StatusCodes.Status403Forbidden)
            : null;

    private static async Task<IResult> Crear(GuardarClienteDto datos, ClaimsPrincipal yo, PosDbContext db, TimeProvider reloj,
        CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);
        if (RevisarCupo(datos, 0, yo) is { } sinPermiso)
            return sinPermiso;

        var limpio = datos.Limpio();
        if (await OtroConDocumentoAsync(db, limpio, idActual: null, ct) is { } otro)
            return DocumentoRepetido(limpio, otro);

        var cliente = new Cliente { CreadoEl = reloj.GetUtcNow() };
        Copiar(limpio, cliente);
        db.Clientes.Add(cliente);
        if (!await GuardarAsync(db, ct))
            return DocumentoRepetido(limpio, null);
        return Results.Created($"{Rutas.Clientes}/{cliente.Id}", ADto(cliente));
    }

    private static async Task<IResult> Actualizar(int id, GuardarClienteDto datos, ClaimsPrincipal yo, PosDbContext db,
        CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var cliente = await db.Clientes.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cliente is not null && RevisarCupo(datos, cliente.CupoCredito, yo) is { } sinPermiso)
            return sinPermiso;
        if (cliente is null)
            return Results.NotFound();

        var limpio = datos.Limpio();
        if (await OtroConDocumentoAsync(db, limpio, idActual: id, ct) is { } otro)
            return DocumentoRepetido(limpio, otro);

        Copiar(limpio, cliente);
        if (!await GuardarAsync(db, ct))
            return DocumentoRepetido(limpio, null);
        return Results.Ok(ADto(cliente));
    }

    /// <summary>Solo se puede eliminar un cliente que no tiene ventas (las ventas guardan quién compró).</summary>
    private static async Task<IResult> Eliminar(int id, PosDbContext db, CancellationToken ct)
    {
        if (await db.Ventas.AnyAsync(v => v.ClienteId == id, ct) || await db.AbonosCredito.AnyAsync(a => a.ClienteId == id, ct))
            return Results.Problem(title: "El cliente tiene ventas",
                detail: "Este cliente ya tiene ventas a su nombre y no se puede eliminar. Puede corregir sus datos.",
                statusCode: StatusCodes.Status409Conflict);

        var borrados = await db.Clientes.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        return borrados == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static void Copiar(GuardarClienteDto d, Cliente c)
    {
        c.TipoDocumento = d.TipoDocumento;
        c.NumeroDocumento = d.NumeroDocumento;
        c.Nombre = d.Nombre;
        c.Telefono = d.Telefono;
        c.Correo = d.Correo;
        c.Direccion = d.Direccion;
        if (d.CupoCredito is { } cupo)
            c.CupoCredito = cupo;
    }

    private static Task<string?> OtroConDocumentoAsync(PosDbContext db, GuardarClienteDto d, int? idActual, CancellationToken ct) =>
        db.Clientes
            .Where(c => c.TipoDocumento == d.TipoDocumento && c.NumeroDocumento == d.NumeroDocumento && c.Id != idActual)
            .Select(c => (string?)c.Nombre)
            .FirstOrDefaultAsync(ct);

    private static async Task<bool> GuardarAsync(PosDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private static IResult DocumentoRepetido(GuardarClienteDto d, string? otro) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarClienteDto.NumeroDocumento)] =
                [$"Ya existe un cliente con {d.TipoDocumento.Sigla()} {d.NumeroDocumento}" + (otro is null ? "." : $": {otro}.")],
        });

    public static ClienteDto ADto(Cliente c, decimal saldo = 0) =>
        new(c.Id, c.TipoDocumento, c.NumeroDocumento, c.Nombre, c.Telefono, c.Correo, c.Direccion, c.CupoCredito, saldo);
}
