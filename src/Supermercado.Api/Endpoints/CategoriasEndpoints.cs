using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Endpoints;

/// <summary>
/// Categorías de productos: las ven todas las cajas; las crea, renombra y elimina un administrador.
/// (También se crean solas al guardar un producto con una categoría nueva.)
/// </summary>
public static class CategoriasEndpoints
{
    public static void MapCategorias(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Categorias).WithTags("Categorías").RequireAuthorization().RequiereLicenciaParaCambios();
        grupo.MapGet("/", Listar);
        grupo.MapPost("/", Crear).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapPut("/{id:int}", Renombrar).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapDelete("/{id:int}", Eliminar).RequireAuthorization(Politicas.Con(Permiso.Productos));
    }

    /// <summary>Todas las categorías en orden alfabético, con cuántos productos activos tiene cada una.</summary>
    private static async Task<IResult> Listar(PosDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Categorias.AsNoTracking()
            .OrderBy(c => c.Nombre)
            .Select(c => new CategoriaDto(c.Id, c.Nombre, db.Productos.Count(p => p.CategoriaId == c.Id && p.Activo)))
            .ToListAsync(ct));

    private static async Task<IResult> Crear(GuardarCategoriaDto datos, PosDbContext db, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var nombre = GuardarCategoriaDto.Limpiar(datos.Nombre);
        if (await BuscarAsync(db, nombre, ct) is not null)
            return Repetida(nombre);

        var categoria = new Categoria { Nombre = nombre };
        db.Categorias.Add(categoria);
        if (!await GuardarAsync(db, ct))
            return Repetida(nombre);
        return Results.Created($"{Rutas.Categorias}/{categoria.Id}", new CategoriaDto(categoria.Id, categoria.Nombre));
    }

    private static async Task<IResult> Renombrar(int id, GuardarCategoriaDto datos, PosDbContext db, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (categoria is null)
            return Results.NotFound();

        var nombre = GuardarCategoriaDto.Limpiar(datos.Nombre);
        if (await BuscarAsync(db, nombre, ct) is { } otra && otra.Id != id)
            return Repetida(nombre);

        categoria.Nombre = nombre;
        if (!await GuardarAsync(db, ct))
            return Repetida(nombre);
        var cantidad = await db.Productos.CountAsync(p => p.CategoriaId == id && p.Activo, ct);
        return Results.Ok(new CategoriaDto(categoria.Id, categoria.Nombre, cantidad));
    }

    /// <summary>
    /// Elimina una categoría. Sus productos pasan a la categoría <paramref name="pasarA"/> o, si no se indica,
    /// quedan sin categoría. Todo junto: si algo falla, no cambia nada.
    /// </summary>
    private static async Task<IResult> Eliminar(int id, int? pasarA, PosDbContext db, CancellationToken ct)
    {
        if (pasarA == id)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(pasarA)] = ["Los productos no se pueden pasar a la misma categoría que se elimina."],
            });

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        if (pasarA is { } destino)
        {
            if (!await db.Categorias.AnyAsync(c => c.Id == destino, ct))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(pasarA)] = ["La categoría a la que se iban a pasar los productos ya no existe."],
                });
            await db.Productos.Where(p => p.CategoriaId == id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CategoriaId, destino), ct);
        }

        var borradas = await db.Categorias.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        if (borradas == 0)
            return Results.NotFound(); // la transacción se descarta: no se movió nada
        await transaccion.CommitAsync(ct);
        return Results.NoContent();
    }

    /// <summary>
    /// La categoría con ese nombre (sin importar mayúsculas), o una nueva lista para guardarse junto con el
    /// producto. Null si el nombre viene vacío (= sin categoría).
    /// </summary>
    public static async Task<Categoria?> BuscarOCrearAsync(PosDbContext db, string? nombre, CancellationToken ct)
    {
        var limpio = GuardarCategoriaDto.Limpiar(nombre);
        if (limpio.Length == 0)
            return null;

        var categoria = await BuscarAsync(db, limpio, ct);
        if (categoria is not null)
            return categoria;

        categoria = new Categoria { Nombre = limpio };
        db.Categorias.Add(categoria);
        return categoria;
    }

    private static Task<Categoria?> BuscarAsync(PosDbContext db, string nombre, CancellationToken ct)
    {
        var minusculas = nombre.ToLower();
        return db.Categorias.FirstOrDefaultAsync(c => c.Nombre.ToLower() == minusculas, ct);
    }

    /// <summary>Guarda; false si otra persona creó una categoría con el mismo nombre al mismo tiempo.</summary>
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

    private static IResult Repetida(string nombre) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarCategoriaDto.Nombre)] = [$"Ya existe la categoría '{nombre}'."],
        });
}
