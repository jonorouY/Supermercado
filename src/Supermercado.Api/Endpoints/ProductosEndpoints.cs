using System.Security.Claims;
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

/// <summary>Crear, consultar, modificar y desactivar productos, y ajustar su inventario.</summary>
public static class ProductosEndpoints
{
    private const int MaximoPorPagina = 500;
    private const int MaximoMovimientos = 500;

    public static void MapProductos(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Productos)
            .WithTags("Productos")
            .RequiereModulo(Modulo.Productos)
            .RequireAuthorization();

        // Consultar: cualquier usuario que haya ingresado. Crear, modificar, desactivar y ajustar
        // inventario: solo administradores.
        grupo.MapGet("/", Listar);
        grupo.MapGet("/{id:int}", ObtenerPorId);
        grupo.MapGet("/codigo/{codigoBarras}", ObtenerPorCodigo);
        grupo.MapPost("/", Crear).RequireAuthorization(Politicas.Administrador);
        grupo.MapPut("/{id:int}", Actualizar).RequireAuthorization(Politicas.Administrador);
        grupo.MapDelete("/{id:int}", Desactivar).RequireAuthorization(Politicas.Administrador);
        grupo.MapPost("/{id:int}/ajustes-stock", AjustarStock).RequireAuthorization(Politicas.Administrador);
        grupo.MapGet("/{id:int}/movimientos", Movimientos).RequireAuthorization(Politicas.Administrador);
    }

    /// <summary>
    /// Lista productos. Se puede buscar por nombre o código, y paginar. Con stockBajo=true trae solo los
    /// que llegaron a su mínimo (los que hay que pedir), del más urgente al menos urgente.
    /// </summary>
    private static async Task<IResult> Listar(PosDbContext db, string? buscar, bool incluirInactivos = false,
        int pagina = 1, int tamano = 100, bool stockBajo = false, CancellationToken ct = default)
    {
        tamano = Math.Clamp(tamano, 1, MaximoPorPagina);
        pagina = Math.Max(1, pagina);

        var consulta = db.Productos.AsNoTracking();
        if (!incluirInactivos)
            consulta = consulta.Where(p => p.Activo);
        if (stockBajo)
        {
            consulta = consulta.Where(p => p.StockMinimo > 0 && p.Stock <= p.StockMinimo);
            if (!string.IsNullOrWhiteSpace(buscar))
            {
                var filtro = $"%{buscar.Trim()}%";
                consulta = consulta.Where(p => EF.Functions.ILike(p.Nombre, filtro) || EF.Functions.ILike(p.CodigoBarras, filtro));
            }
            return Results.Ok(await consulta
                .OrderBy(p => p.Stock - p.StockMinimo).ThenBy(p => p.Nombre)
                .Skip((pagina - 1) * tamano)
                .Take(tamano)
                .Select(p => ADto(p))
                .ToListAsync(ct));
        }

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
        var producto = await LeerAsync(db, id, ct);
        return producto is null ? Results.NotFound() : Results.Ok(producto);
    }

    /// <summary>Lo usa la caja al pasar el lector de código de barras.</summary>
    private static async Task<IResult> ObtenerPorCodigo(string codigoBarras, PosDbContext db, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking()
            .FirstOrDefaultAsync(p => p.CodigoBarras == codigoBarras.Trim(), ct);
        return producto is null ? Results.NotFound() : Results.Ok(ADto(producto));
    }

    private static async Task<IResult> Crear(GuardarProductoDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: null, ct))
            return CodigoRepetido(datos.CodigoBarras);

        var ahora = reloj.GetUtcNow();
        var producto = new Producto { CreadoEl = ahora, Stock = datos.Stock };
        Copiar(datos, producto, ahora);
        db.Productos.Add(producto);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        var error = await GuardarAsync(db, datos.CodigoBarras, ct);
        if (error is not null)
            return error;

        // El inventario con que se crea también queda en el historial.
        if (datos.Stock != 0)
        {
            db.MovimientosInventario.Add(NuevoMovimiento(producto.Id, TipoMovimiento.InventarioInicial, datos.Stock,
                nota: null, yo.UsuarioId(), ahora));
            await db.SaveChangesAsync(ct);
        }

        await transaccion.CommitAsync(ct);
        return Results.Created($"{Rutas.Productos}/{producto.Id}", ADto(producto));
    }

    /// <summary>
    /// Modifica los datos del producto. El inventario NO se reemplaza por el del formulario: se aplica
    /// solo la diferencia entre lo que el formulario mostraba al abrirse y lo que quedó escrito, así
    /// no se pierden las ventas que las cajas hicieron mientras tanto.
    /// </summary>
    private static async Task<IResult> Actualizar(int id, GuardarProductoDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        if (datos.Version is int versionLeida && versionLeida != producto.Version)
            return ProductoModificado();

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: id, ct))
            return CodigoRepetido(datos.CodigoBarras);

        var ahora = reloj.GetUtcNow();
        Copiar(datos, producto, ahora);
        producto.Version++;

        var diferencia = datos.StockAnterior is decimal anterior ? datos.Stock - anterior : 0m;

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        var error = await GuardarAsync(db, datos.CodigoBarras, ct);
        if (error is not null)
            return error;

        if (diferencia != 0)
        {
            await Inventario.SumarStockAsync(db, id, diferencia, ahora, ct);
            db.MovimientosInventario.Add(NuevoMovimiento(id, TipoMovimiento.Ajuste, diferencia,
                "Modificación del producto", yo.UsuarioId(), ahora));
            await db.SaveChangesAsync(ct);
        }

        await transaccion.CommitAsync(ct);

        // Se vuelve a leer: el stock pudo cambiar por ventas o por el ajuste.
        return Results.Ok(await LeerAsync(db, id, ct));
    }

    /// <summary>No borra el producto: lo marca como inactivo para conservar el historial.</summary>
    private static async Task<IResult> Desactivar(int id, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        producto.Activo = false;
        producto.ActualizadoEl = reloj.GetUtcNow();
        producto.Version++;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ProductoModificado();
        }
        return Results.NoContent();
    }

    /// <summary>
    /// Suma o resta inventario (llegó mercancía, conteo físico, daño...). La cantidad es relativa,
    /// por eso funciona aunque las cajas estén vendiendo ese producto en ese momento.
    /// </summary>
    private static async Task<IResult> AjustarStock(int id, AjusteStockDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var ahora = reloj.GetUtcNow();
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        if (await Inventario.SumarStockAsync(db, id, datos.Cantidad, ahora, ct) == 0)
            return Results.NotFound();

        var nota = string.IsNullOrWhiteSpace(datos.Nota) ? null : datos.Nota.Trim();
        db.MovimientosInventario.Add(NuevoMovimiento(id, datos.Tipo, datos.Cantidad, nota, yo.UsuarioId(), ahora));
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        return Results.Ok(await LeerAsync(db, id, ct));
    }

    /// <summary>Historial de inventario de un producto, del más reciente al más antiguo.</summary>
    private static async Task<IResult> Movimientos(int id, PosDbContext db, int limite = 100, CancellationToken ct = default)
    {
        if (!await db.Productos.AnyAsync(p => p.Id == id, ct))
            return Results.NotFound();

        var movimientos = await db.MovimientosInventario.AsNoTracking()
            .Where(m => m.ProductoId == id)
            .OrderByDescending(m => m.FechaHora).ThenByDescending(m => m.Id)
            .Take(Math.Clamp(limite, 1, MaximoMovimientos))
            .Select(m => new MovimientoInventarioDto(m.Id, m.ProductoId, m.Tipo, m.Cantidad, m.Nota, m.VentaId,
                m.UsuarioId, m.FechaHora))
            .ToListAsync(ct);

        return Results.Ok(movimientos);
    }

    /// <summary>Copia los datos del formulario, menos el inventario (ver <see cref="Actualizar"/>).</summary>
    private static void Copiar(GuardarProductoDto datos, Producto producto, DateTimeOffset ahora)
    {
        producto.CodigoBarras = datos.CodigoBarras.Trim();
        producto.Nombre = datos.Nombre.Trim();
        producto.PrecioVenta = datos.PrecioVenta;
        producto.Costo = datos.Costo;
        producto.PorcentajeIva = datos.PorcentajeIva;
        producto.Activo = datos.Activo;
        if (datos.StockMinimo is decimal minimo) // null = dejar el que tenía
            producto.StockMinimo = minimo;
        producto.ActualizadoEl = ahora;
    }

    private static MovimientoInventario NuevoMovimiento(int productoId, TipoMovimiento tipo, decimal cantidad,
        string? nota, int usuarioId, DateTimeOffset ahora) =>
        new()
        {
            ProductoId = productoId,
            Tipo = tipo,
            Cantidad = cantidad,
            Nota = nota,
            UsuarioId = usuarioId,
            FechaHora = ahora,
        };

    private static async Task<ProductoDto?> LeerAsync(PosDbContext db, int id, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return producto is null ? null : ADto(producto);
    }

    private static Task<bool> CodigoEnUsoAsync(PosDbContext db, string codigo, int? idActual, CancellationToken ct)
    {
        var limpio = codigo.Trim();
        return db.Productos.AnyAsync(p => p.CodigoBarras == limpio && p.Id != idActual, ct);
    }

    /// <summary>
    /// Guarda cambios. Devuelve null si salió bien, o el error para la caja si el código de barras ya
    /// existe (dos cajas crearon el mismo código al mismo tiempo) o si otra persona modificó el producto.
    /// </summary>
    private static async Task<IResult?> GuardarAsync(PosDbContext db, string codigo, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ProductoModificado();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return CodigoRepetido(codigo);
        }
    }

    private static IResult CodigoRepetido(string codigo) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarProductoDto.CodigoBarras)] = [$"Ya existe un producto con el código '{codigo.Trim()}'."],
        });

    private static IResult ProductoModificado() =>
        Results.Problem(
            title: Problemas.ProductoModificado,
            detail: "Alguien guardó cambios en este producto mientras usted lo editaba. Ciérrelo y ábralo de nuevo para ver los datos actuales.",
            statusCode: StatusCodes.Status409Conflict);

    private static ProductoDto ADto(Producto p) =>
        new(p.Id, p.CodigoBarras, p.Nombre, p.PrecioVenta, p.Costo, p.PorcentajeIva, p.Stock, p.Activo, p.ActualizadoEl, p.Version,
            p.StockMinimo);
}
