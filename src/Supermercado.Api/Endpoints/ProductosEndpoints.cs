using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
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
            .RequiereLicenciaParaCambios()
            .RequireAuthorization();

        // Consultar: cualquier usuario que haya ingresado. Crear, modificar, desactivar y ajustar
        // inventario: solo administradores.
        grupo.MapGet("/", Listar);
        grupo.MapGet("/{id:int}", ObtenerPorId);
        grupo.MapGet("/codigo/{codigoBarras}", ObtenerPorCodigo);
        grupo.MapGet("/balanza/{codigo}", ObtenerPorCodigoBalanza);
        grupo.MapGet("/proveedores", ProveedoresParaProducto).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapPost("/", Crear).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapPut("/{id:int}", Actualizar).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapDelete("/{id:int}", Desactivar).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapDelete("/{id:int}/definitivo", Eliminar).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapPost("/{id:int}/ajustes-stock", AjustarStock).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapGet("/{id:int}/movimientos", Movimientos).RequireAuthorization(Politicas.Con(Permiso.Productos));
        grupo.MapPost("/importar", Importar).RequireAuthorization(Politicas.Con(Permiso.Productos));
    }

    /// <summary>
    /// Importa productos desde un Excel (ya leído por la caja). Los códigos nuevos se crean con inventario 0;
    /// los que ya existen se actualizan con lo que traiga la fila (nombre, precio, costo, IVA, mínimo) y
    /// conservan su inventario. El inventario siempre se maneja con F8 → F3 (y las ventas).
    /// Con SoloRevisar no guarda nada: devuelve la vista previa. Al guardar, o se guarda todo o nada.
    /// </summary>
    private static async Task<IResult> Importar(ImportarProductosDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        if (datos.Filas is not { Count: > 0 })
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Filas"] = ["El archivo no tiene productos."] });
        if (datos.Filas.Count > ImportarProductosDto.MaximoFilas)
            return Results.ValidationProblem(new Dictionary<string, string[]>
                { ["Filas"] = [$"Se pueden importar máximo {ImportarProductosDto.MaximoFilas:N0} productos a la vez."] });

        var codigos = datos.Filas.Select(f => f.CodigoBarras?.Trim()).OfType<string>().Where(c => c.Length > 0).Distinct().ToList();
        var consulta = datos.SoloRevisar ? db.Productos.AsNoTracking() : db.Productos;
        var existentes = await consulta.Where(p => codigos.Contains(p.CodigoBarras)).ToDictionaryAsync(p => p.CodigoBarras, ct);

        var ahora = reloj.GetUtcNow();
        var filas = new List<FilaResultadoDto>();
        var nuevos = new List<Producto>();
        var primeraFilaDe = new Dictionary<string, int>();

        foreach (var fila in datos.Filas)
        {
            var codigo = fila.CodigoBarras?.Trim() ?? "";
            existentes.TryGetValue(codigo, out var existente);
            var nombre = fila.Nombre?.Trim() is { Length: > 0 } n ? n : existente?.Nombre ?? "";

            FilaResultadoDto Error(string motivo) => new(fila.NumeroFila, codigo, nombre, AccionImportacion.Error, motivo);

            if (fila.ErrorLectura is not null)
            {
                filas.Add(Error(fila.ErrorLectura));
                continue;
            }
            if (codigo.Length == 0)
            {
                filas.Add(Error("Falta el código de barras."));
                continue;
            }
            if (!primeraFilaDe.TryAdd(codigo, fila.NumeroFila))
            {
                filas.Add(Error($"El código está repetido en el archivo (ya está en la fila {primeraFilaDe[codigo]})."));
                continue;
            }

            if (existente is not null)
            {
                var propuesto = new GuardarProductoDto(codigo, nombre, fila.PrecioVenta ?? existente.PrecioVenta,
                    fila.Costo ?? existente.Costo, fila.PorcentajeIva ?? existente.PorcentajeIva, Stock: 0,
                    StockMinimo: fila.StockMinimo ?? existente.StockMinimo);
                var errores = propuesto.Validar(precioAnterior: existente.PrecioVenta);
                if (errores.Count > 0)
                {
                    filas.Add(Error(string.Join(" ", errores.Values.SelectMany(v => v))));
                    continue;
                }

                var cambios = new List<string>();
                if (propuesto.Nombre != existente.Nombre) cambios.Add($"Nombre: «{existente.Nombre}» → «{propuesto.Nombre}»");
                if (propuesto.PrecioVenta != existente.PrecioVenta) cambios.Add($"Precio: {Pesos(existente.PrecioVenta)} → {Pesos(propuesto.PrecioVenta)}");
                if (propuesto.Costo != existente.Costo) cambios.Add($"Costo: {Pesos(existente.Costo)} → {Pesos(propuesto.Costo)}");
                if (propuesto.PorcentajeIva != existente.PorcentajeIva) cambios.Add($"IVA: {existente.PorcentajeIva:0.##} % → {propuesto.PorcentajeIva:0.##} %");
                if (propuesto.StockMinimo != existente.StockMinimo) cambios.Add($"Mínimo: {existente.StockMinimo:0.###} → {propuesto.StockMinimo:0.###}");

                var notaStock = fila.Stock is decimal s && s != existente.Stock
                    ? " (El inventario no se cambia al importar: para ajustarlo use F8 → F3.)"
                    : "";

                if (cambios.Count == 0)
                {
                    filas.Add(new(fila.NumeroFila, codigo, nombre, AccionImportacion.SinCambios, "Ya está al día." + notaStock));
                    continue;
                }

                filas.Add(new(fila.NumeroFila, codigo, nombre, AccionImportacion.Actualizar, string.Join(" · ", cambios) + notaStock));
                if (!datos.SoloRevisar)
                {
                    existente.Nombre = propuesto.Nombre;
                    existente.PrecioVenta = propuesto.PrecioVenta;
                    existente.Costo = propuesto.Costo;
                    existente.PorcentajeIva = propuesto.PorcentajeIva;
                    existente.StockMinimo = propuesto.StockMinimo ?? existente.StockMinimo;
                    existente.ActualizadoEl = ahora;
                    existente.Version++;
                }
                continue;
            }

            // Producto nuevo: nombre, precio e IVA son obligatorios.
            var faltan = new List<string>();
            if (nombre.Length == 0) faltan.Add("el nombre");
            if (fila.PrecioVenta is null) faltan.Add("el precio");
            if (fila.PorcentajeIva is null) faltan.Add("el IVA (19, 5 o 0)");
            if (faltan.Count > 0)
            {
                filas.Add(Error("Producto nuevo: falta " + string.Join(", ", faltan) + "."));
                continue;
            }

            // Los productos nuevos empiezan con inventario 0 (puede que no lo manejen o no lo tengan aún):
            // el inventario se registra después con F8 → F3 (llegó mercancía / conteo físico).
            var nuevo = new GuardarProductoDto(codigo, nombre, fila.PrecioVenta!.Value, fila.Costo ?? 0, fila.PorcentajeIva!.Value,
                Stock: 0, StockMinimo: fila.StockMinimo ?? 0);
            var erroresNuevo = nuevo.Validar();
            if (erroresNuevo.Count > 0)
            {
                filas.Add(Error(string.Join(" ", erroresNuevo.Values.SelectMany(v => v))));
                continue;
            }

            var notaInventario = fila.Stock is decimal st && st != 0
                ? " (El inventario del archivo no se usa: empieza en 0; regístrelo con F8 → F3.)"
                : "";
            filas.Add(new(fila.NumeroFila, codigo, nombre, AccionImportacion.Crear,
                $"Precio {Pesos(nuevo.PrecioVenta)} · IVA {nuevo.PorcentajeIva:0.##} % · Inventario 0" + notaInventario));
            if (!datos.SoloRevisar)
            {
                var producto = new Producto { CreadoEl = ahora, Stock = 0 };
                Copiar(nuevo, producto, ahora);
                nuevos.Add(producto);
            }
        }

        var cuenta = filas.GroupBy(f => f.Accion).ToDictionary(g => g.Key, g => g.Count());
        int Cuantos(AccionImportacion a) => cuenta.GetValueOrDefault(a);

        if (!datos.SoloRevisar && Cuantos(AccionImportacion.Crear) + Cuantos(AccionImportacion.Actualizar) > 0)
        {
            await using var transaccion = await db.Database.BeginTransactionAsync(ct);
            db.Productos.AddRange(nuevos);
            var error = await GuardarAsync(db, "(uno de los códigos del archivo)", ct);
            if (error is not null)
                return error;
            await transaccion.CommitAsync(ct);
        }

        return Results.Ok(new ResultadoImportacionDto(!datos.SoloRevisar, Cuantos(AccionImportacion.Crear),
            Cuantos(AccionImportacion.Actualizar), Cuantos(AccionImportacion.SinCambios), Cuantos(AccionImportacion.Error),
            filas));
    }

    private static string Pesos(decimal valor) => Supermercado.Contratos.Tiquetes.DisenoTiquete.Dinero(valor);

    /// <summary>
    /// Lista productos. Se puede buscar por nombre o código, y paginar. Con stockBajo=true trae solo los
    /// que llegaron a su mínimo (los que hay que pedir), del más urgente al menos urgente.
    /// </summary>
    private static async Task<IResult> Listar(PosDbContext db, TimeProvider reloj, ClaimsPrincipal yo, string? buscar, bool incluirInactivos = false,
        int pagina = 1, int tamano = 100, bool stockBajo = false, int? categoriaId = null, bool granel = false, bool detallePedido = false,
        CancellationToken ct = default)
    {
        tamano = Math.Clamp(tamano, 1, MaximoPorPagina);
        pagina = Math.Max(1, pagina);

        var consulta = db.Productos.AsNoTracking().Include(p => p.Categoria).AsQueryable();
        if (categoriaId is 0) // 0 = los que no tienen categoría
            consulta = consulta.Where(p => p.CategoriaId == null);
        else if (categoriaId is { } idCategoria)
            consulta = consulta.Where(p => p.CategoriaId == idCategoria);
        if (!incluirInactivos)
            consulta = consulta.Where(p => p.Activo);
        if (granel)
            consulta = consulta.Where(p => p.EsGranel);
        if (stockBajo)
        {
            consulta = consulta.Where(p => p.StockMinimo > 0 && p.Stock <= p.StockMinimo);
            if (!string.IsNullOrWhiteSpace(buscar))
            {
                var filtro = Busqueda.Patron(buscar);
                consulta = consulta.Where(p => EF.Functions.Like(PosDbContext.SinTildes(p.Nombre), filtro) || EF.Functions.ILike(p.CodigoBarras, filtro));
            }
            var conPedido = detallePedido && yo.Puede(Permiso.Productos);
            var ordenados = conPedido
                ? consulta.Include(p => p.Proveedor).OrderBy(p => p.Stock > 0).ThenBy(p => p.Stock / p.StockMinimo)
                : consulta.OrderBy(p => p.Stock - p.StockMinimo);
            var faltantes = await ordenados.ThenBy(p => p.Nombre).ThenBy(p => p.Id)
                .Skip((pagina - 1) * tamano)
                .Take(tamano)
                .ToListAsync(ct);
            if (!conPedido || faltantes.Count == 0)
                return Results.Ok(faltantes.Select(ADto).ToList());

            var ids = faltantes.Select(p => p.Id).ToArray();
            var hasta = reloj.GetUtcNow();
            var desde = hasta.AddDays(-ProductoDto.DiasVentaDiaria);
            var vendidos = await db.Ventas.AsNoTracking()
                .Where(v => v.AnuladaEl == null && v.FechaHora >= desde && v.FechaHora <= hasta)
                .SelectMany(v => v.Detalles)
                .Where(d => d.ProductoId.HasValue && ids.Contains(d.ProductoId.Value))
                .GroupBy(d => d.ProductoId!.Value)
                .Select(g => new { Id = g.Key, Total = g.Sum(d => d.Cantidad) })
                .ToDictionaryAsync(g => g.Id, g => g.Total, ct);
            return Results.Ok(faltantes.Select(p => ADto(p) with
            {
                VentaDiaria = vendidos.GetValueOrDefault(p.Id) / ProductoDto.DiasVentaDiaria,
            }).ToList());
        }

        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = Busqueda.Patron(buscar);
            consulta = consulta.Where(p => EF.Functions.Like(PosDbContext.SinTildes(p.Nombre), texto) || EF.Functions.ILike(p.CodigoBarras, texto));
        }

        // Se leen los productos (con su categoría) y luego se convierten.
        var productos = await consulta
            .OrderBy(p => p.Nombre)
            .Skip((pagina - 1) * tamano)
            .Take(tamano)
            .ToListAsync(ct);

        return Results.Ok(productos.Select(ADto).ToList());
    }

    private static async Task<IResult> ObtenerPorId(int id, PosDbContext db, CancellationToken ct)
    {
        var producto = await LeerAsync(db, id, ct);
        return producto is null ? Results.NotFound() : Results.Ok(producto);
    }

    private static async Task<IResult> ProveedoresParaProducto(PosDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Proveedores.AsNoTracking().OrderBy(p => p.Nombre).ThenBy(p => p.Id)
            .Select(p => new ProveedorOpcionDto(p.Id, p.Nombre)).ToListAsync(ct));

    /// <summary>Lo usa la caja al pasar el lector de código de barras.</summary>
    private static async Task<IResult> ObtenerPorCodigo(string codigoBarras, PosDbContext db, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking().Include(p => p.Categoria)
            .FirstOrDefaultAsync(p => p.CodigoBarras == codigoBarras.Trim(), ct);
        return producto is null ? Results.NotFound() : Results.Ok(ADto(producto));
    }

    /// <summary>
    /// Lo usa la caja al pasar una etiqueta de la balanza: busca el producto por su código de balanza (PLU).
    /// "00001" y "1" son el mismo código.
    /// </summary>
    private static async Task<IResult> ObtenerPorCodigoBalanza(string codigo, PosDbContext db, CancellationToken ct)
    {
        var limpio = CodigoBalanza.Normalizar(codigo);
        if (limpio is null || CodigoBalanza.Revisar(limpio) is not null)
            return Results.NotFound();
        var catalogo = db.Productos.AsNoTracking().Include(p => p.Categoria);
        var producto = await catalogo.FirstOrDefaultAsync(p => p.CodigoBalanza == limpio, ct);
        if (producto is not null)
            return Results.Ok(ADto(producto));

        var codigos = Enumerable.Range(limpio.Length, CodigoBalanza.MaximoLargo - limpio.Length + 1)
            .Select(largo => limpio.PadLeft(largo, '0')).ToArray();
        var coincidencias = await catalogo
            .Where(p => p.EsGranel && p.Activo && p.CodigoBalanza == null && codigos.Contains(p.CodigoBarras))
            .Take(2).ToListAsync(ct);
        return coincidencias.Count switch
        {
            0 => Results.NotFound(),
            1 => Results.Ok(ADto(coincidencias[0])),
            _ => Results.Problem(detail: $"El código {limpio} de la etiqueta coincide con varios productos a granel. Usa códigos de barras distintos.",
                statusCode: StatusCodes.Status409Conflict),
        };
    }

    private static async Task<IResult> Crear(GuardarProductoDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: null, ct))
            return CodigoRepetido(datos.CodigoBarras);
        if (await BalanzaEnUsoAsync(db, datos.CodigoBalanza, idActual: null, ct) is { } otroConBalanza)
            return BalanzaRepetida(datos.CodigoBalanza!, otroConBalanza);

        var ahora = reloj.GetUtcNow();
        var producto = new Producto { CreadoEl = ahora, Stock = datos.Stock };
        if (!await AsignarProveedorAsync(db, producto, datos.ProveedorId, ct))
            return ProveedorNoDisponible();
        Copiar(datos, producto, ahora);
        await AsignarCategoriaAsync(db, producto, datos.Categoria, ct);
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
        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        // Con el precio guardado: un producto viejo en $0 se puede seguir modificando sin ponerle precio.
        var errores = datos.Validar(precioAnterior: producto.PrecioVenta);
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        if (datos.Version is int versionLeida && versionLeida != producto.Version)
            return ProductoModificado();

        if (await CodigoEnUsoAsync(db, datos.CodigoBarras, idActual: id, ct))
            return CodigoRepetido(datos.CodigoBarras);
        if (await BalanzaEnUsoAsync(db, datos.CodigoBalanza, idActual: id, ct) is { } otroConBalanza)
            return BalanzaRepetida(datos.CodigoBalanza!, otroConBalanza);

        var ahora = reloj.GetUtcNow();
        if (!await AsignarProveedorAsync(db, producto, datos.ProveedorId, ct))
            return ProveedorNoDisponible();
        Copiar(datos, producto, ahora);
        await AsignarCategoriaAsync(db, producto, datos.Categoria, ct);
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

    /// <summary>
    /// Borra el producto de verdad (uno creado por error). Solo si nunca se ha vendido: con ventas, el historial
    /// las necesita y se desactiva. Se borran también sus movimientos de inventario (llegadas, conteos...).
    /// </summary>
    private static async Task<IResult> Eliminar(int id, PosDbContext db, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (producto is null)
            return Results.NotFound();

        if (await db.Ventas.AnyAsync(v => v.Detalles.Any(d => d.ProductoId == id), ct))
            return Results.Problem(title: Problemas.ProductoConVentas,
                detail: $"«{producto.Nombre}» ya se ha vendido. Para no perder esas ventas no se elimina: desactívelo " +
                        "(no se podrá vender ni saldrá en las búsquedas).",
                statusCode: StatusCodes.Status409Conflict);

        await db.MovimientosInventario.Where(m => m.ProductoId == id).ExecuteDeleteAsync(ct);
        await db.Productos.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.NoContent();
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

        // Llegó mercancía con otro costo: se actualiza el costo del producto (y su versión, para que un
        // formulario abierto con el costo viejo no lo pise).
        if (datos.CostoUnitario is { } costo)
            await db.Productos.Where(p => p.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Costo, costo).SetProperty(p => p.Version, p => p.Version + 1), ct);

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
                m.UsuarioId, m.FechaHora, db.Usuarios.Where(u => u.Id == m.UsuarioId).Select(u => u.NombreUsuario).FirstOrDefault()))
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
        if (datos.CodigoBalanza is not null) // null = dejar el que tenía; vacío = quitarlo
            producto.CodigoBalanza = CodigoBalanza.Normalizar(datos.CodigoBalanza);
        if (datos.EsGranel is { } granel)
        {
            producto.EsGranel = granel;
            if (!granel)
                producto.CodigoBalanza = null;
        }
        else if (producto.CodigoBalanza is not null)
        {
            producto.EsGranel = true;
        }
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
        var producto = await db.Productos.AsNoTracking().Include(p => p.Categoria).Include(p => p.Proveedor)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
        return producto is null ? null : ADto(producto);
    }

    private static Task<bool> CodigoEnUsoAsync(PosDbContext db, string codigo, int? idActual, CancellationToken ct)
    {
        var limpio = codigo.Trim();
        return db.Productos.AnyAsync(p => p.CodigoBarras == limpio && p.Id != idActual, ct);
    }

    /// <summary>
    /// Pone la categoría escrita (la busca sin importar mayúsculas o la crea). Null = dejar la que tenía;
    /// vacío = sin categoría.
    /// </summary>
    private static async Task AsignarCategoriaAsync(PosDbContext db, Producto producto, string? nombre, CancellationToken ct)
    {
        if (nombre is null)
            return;
        var categoria = await CategoriasEndpoints.BuscarOCrearAsync(db, nombre, ct);
        producto.Categoria = categoria;
        if (categoria is null)
            producto.CategoriaId = null;
    }

    private static async Task<bool> AsignarProveedorAsync(PosDbContext db, Producto producto, int? id, CancellationToken ct)
    {
        if (id is null)
            return true;
        var proveedor = id == 0 ? null : await db.Proveedores.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (id != 0 && proveedor is null)
            return false;
        producto.Proveedor = proveedor;
        producto.ProveedorId = proveedor?.Id;
        return true;
    }

    private static IResult ProveedorNoDisponible() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        [nameof(GuardarProductoDto.ProveedorId)] = ["Ese proveedor ya no está disponible. Seleccione otro proveedor."],
    });

    /// <summary>Nombre del otro producto que ya tiene ese código de balanza (null si está libre o viene vacío).</summary>
    private static async Task<string?> BalanzaEnUsoAsync(PosDbContext db, string? codigo, int? idActual, CancellationToken ct)
    {
        var limpio = CodigoBalanza.Normalizar(codigo);
        if (limpio is null)
            return null;
        return await db.Productos
            .Where(p => p.CodigoBalanza == limpio && p.Id != idActual)
            .Select(p => p.Nombre)
            .FirstOrDefaultAsync(ct);
    }

    private static IResult BalanzaRepetida(string codigo, string otroProducto) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarProductoDto.CodigoBalanza)] =
                [$"El código de balanza {CodigoBalanza.Normalizar(codigo)} ya lo tiene '{otroProducto}'."],
        });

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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.ForeignKeyViolation, ConstraintName: "FK_productos_proveedores_ProveedorId" })
        {
            return ProveedorNoDisponible();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // Dos administradores pusieron el mismo código a la vez: se dice cuál de los dos códigos chocó.
            if (pg.ConstraintName?.Contains(nameof(Producto.CodigoBalanza)) == true)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(GuardarProductoDto.CodigoBalanza)] = ["Ese código de balanza ya lo tiene otro producto."],
                });
            if (pg.ConstraintName?.Contains("categorias") == true)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(GuardarProductoDto.Categoria)] = ["Otra persona acaba de crear esa categoría. Guarde otra vez."],
                });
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
            p.StockMinimo, p.CodigoBalanza, p.CategoriaId, p.Categoria?.Nombre, p.EsGranel, p.ProveedorId, p.Proveedor?.Nombre);
}
