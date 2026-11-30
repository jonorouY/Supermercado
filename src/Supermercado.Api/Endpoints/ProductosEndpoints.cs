using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Endpoints;

/// <summary>Crear, consultar, modificar y desactivar productos.</summary>
public static class ProductosEndpoints
{
    private const int MaximoPorPagina = 500;

    public static void MapProductos(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Productos)
            .WithTags("Productos")
            .RequiereModulo(Modulo.Productos)
            .RequireAuthorization();

        // Consultar: cualquier usuario que haya ingresado. Crear, modificar y desactivar: solo administradores.
        grupo.MapGet("/", Listar);
        grupo.MapGet("/{id:int}", ObtenerPorId);
        grupo.MapGet("/codigo/{codigoBarras}", ObtenerPorCodigo);
        grupo.MapPost("/", Crear).RequireAuthorization(Politicas.Administrador);
        grupo.MapPut("/{id:int}", Actualizar).RequireAuthorization(Politicas.Administrador);
        grupo.MapDelete("/{id:int}", Desactivar).RequireAuthorization(Politicas.Administrador);
    }

    /// <summary>Lista productos. Se puede buscar por nombre o código, y paginar.</summary>
    private static async Task<IResult> Listar(PosDbContext db, string? buscar, bool incluirInactivos = false,
        int pagina = 1, int tamano = 100, CancellationToken ct = default)
    {
        tamano = Math.Clamp(tamano, 1, MaximoPorPagina);
        pagina = Math.Max(1, pagina);

        var consulta = db.Productos.AsNoTracking();
        if (!incluirInactivos)
            consulta = consulta.Where(p => p.Activo);

        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = $"%{buscar.Trim()}%";
            consulta = consulta.Where(p => EF.Functions.ILike(p.Nombre, texto) || EF.Functions.ILike(p.CodigoBarras, texto));
        }

        var productos = await consulta
            .OrderBy(p => p.Nombre)
            .Skip((pagina - 1) * tamano)
            .Take(tamano)
            .Select(p => ADto(p))
            .ToListAsync(ct);

        return Results.Ok(productos);
    }

    private static async Task<IResult> ObtenerPorId(int id, PosDbContext db, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return producto is null ? Results.NotFound() : Results.Ok(ADto(producto));
    }

    /// <summary>Lo usa la caja al pasar el lector de código de barras.</summary>
    private static async Task<IResult> ObtenerPorCodigo(string codigoBarras, PosDbContext db, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking()
            .FirstOrDefaultAsync(p => p.CodigoBarras == codigoBarras.Trim(), ct);
        return producto is null ? Results.NotFound() : Results.Ok(ADto(producto));
    }

    private static async Task<IResult> Crear(GuardarProductoDto datos, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: null, ct))
            return CodigoRepetido(datos.CodigoBarras);

        var ahora = reloj.GetUtcNow();
        var producto = new Producto { CreadoEl = ahora };
        Copiar(datos, producto, ahora);
        db.Productos.Add(producto);

        if (!await GuardarAsync(db, ct))
            return CodigoRepetido(datos.CodigoBarras);

        return Results.Created($"{Rutas.Productos}/{producto.Id}", ADto(producto));
    }

    private static async Task<IResult> Actualizar(int id, GuardarProductoDto datos, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: id, ct))
            return CodigoRepetido(datos.CodigoBarras);

        Copiar(datos, producto, reloj.GetUtcNow());

        if (!await GuardarAsync(db, ct))
            return CodigoRepetido(datos.CodigoBarras);

        return Results.Ok(ADto(producto));
    }

    /// <summary>No borra el producto: lo marca como inactivo para conservar el historial.</summary>
    private static async Task<IResult> Desactivar(int id, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        producto.Activo = false;
        producto.ActualizadoEl = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static void Copiar(GuardarProductoDto datos, Producto producto, DateTimeOffset ahora)
    {
        producto.CodigoBarras = datos.CodigoBarras.Trim();
        producto.Nombre = datos.Nombre.Trim();
        producto.PrecioVenta = datos.PrecioVenta;
        producto.Costo = datos.Costo;
        producto.PorcentajeIva = datos.PorcentajeIva;
        producto.Stock = datos.Stock;
        producto.Activo = datos.Activo;
        producto.ActualizadoEl = ahora;
    }

    private static Task<bool> CodigoEnUsoAsync(PosDbContext db, string codigo, int? idActual, CancellationToken ct)
    {
        var limpio = codigo.Trim();
        return db.Productos.AnyAsync(p => p.CodigoBarras == limpio && p.Id != idActual, ct);
    }

    /// <summary>
    /// Guarda cambios. Devuelve false si el código de barras ya existe
    /// (por si dos cajas crean el mismo código al mismo tiempo).
    /// </summary>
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

    private static IResult CodigoRepetido(string codigo) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarProductoDto.CodigoBarras)] = [$"Ya existe un producto con el código '{codigo.Trim()}'."],
        });

    private static ProductoDto ADto(Producto p) =>
        new(p.Id, p.CodigoBarras, p.Nombre, p.PrecioVenta, p.Costo, p.PorcentajeIva, p.Stock, p.Activo, p.ActualizadoEl);
}
