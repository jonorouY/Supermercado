using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;

namespace Supermercado.Api.Endpoints;

/// <summary>
/// Clientes: los cajeros los buscan, crean y corrigen al cobrar; solo un administrador los elimina
/// (y solo si no tienen ventas).
/// </summary>
public static class ClientesEndpoints
{
    private const int MaximoEnListado = 100;

    public static void MapClientes(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Clientes).WithTags("Clientes").RequireAuthorization();
        grupo.MapGet("/", Listar);
        grupo.MapGet("/{id:int}", ObtenerPorId);
        grupo.MapPost("/", Crear);
        grupo.MapPut("/{id:int}", Actualizar);
        grupo.MapDelete("/{id:int}", Eliminar).RequireAuthorization(Politicas.Administrador);
    }

    /// <summary>Busca por nombre o número de documento (sin puntos). Sin búsqueda, los más recientes.</summary>
    private static async Task<IResult> Listar(PosDbContext db, string? buscar, CancellationToken ct)
    {
        var consulta = db.Clientes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = $"%{buscar.Trim()}%";
            var documento = $"%{GuardarClienteDto.LimpiarDocumento(buscar)}%";
            consulta = consulta
                .Where(c => EF.Functions.ILike(c.Nombre, texto) || EF.Functions.ILike(c.NumeroDocumento, documento))
                .OrderBy(c => c.Nombre);
        }
        else
        {
            consulta = consulta.OrderByDescending(c => c.Id);
        }

        var clientes = await consulta.Take(MaximoEnListado).ToListAsync(ct);
        return Results.Ok(clientes.Select(ADto).ToList());
    }

    private static async Task<IResult> ObtenerPorId(int id, PosDbContext db, CancellationToken ct)
    {
        var cliente = await db.Clientes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        return cliente is null ? Results.NotFound() : Results.Ok(ADto(cliente));
    }

    private static async Task<IResult> Crear(GuardarClienteDto datos, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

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

    private static async Task<IResult> Actualizar(int id, GuardarClienteDto datos, PosDbContext db, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var cliente = await db.Clientes.FirstOrDefaultAsync(c => c.Id == id, ct);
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
        if (await db.Ventas.AnyAsync(v => v.ClienteId == id, ct))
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

    public static ClienteDto ADto(Cliente c) =>
        new(c.Id, c.TipoDocumento, c.NumeroDocumento, c.Nombre, c.Telefono, c.Correo, c.Direccion);
}
