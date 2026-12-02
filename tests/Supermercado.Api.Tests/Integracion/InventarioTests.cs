using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// El inventario no se pierde cuando un administrador edita un producto mientras las cajas venden,
/// y cada cambio queda en el historial.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class InventarioTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Editar_producto_no_borra_las_ventas_hechas_mientras_el_formulario_estaba_abierto()
    {
        var producto = await CrearProductoAsync(stock: 10m);

        // El administrador abre el formulario (ve 10). Mientras tanto una caja vende 2.
        await VenderAsync(producto, 2m);

        // Cambia el inventario a 15 en el formulario (+5 sobre lo que veía) y guarda.
        var guardado = await ActualizarAsync(producto, stock: 15m, stockAnterior: 10m, producto.Version);

        Assert.Equal(13m, guardado.Stock); // 10 - 2 vendidos + 5 del ajuste
        Assert.Equal(producto.Version + 1, guardado.Version);

        var movimientos = await MovimientosAsync(producto.Id);
        Assert.Equal(
            [(TipoMovimiento.InventarioInicial, 10m), (TipoMovimiento.Venta, -2m), (TipoMovimiento.Ajuste, 5m)],
            movimientos.OrderBy(m => m.Id).Select(m => (m.Tipo, m.Cantidad)));
        Assert.NotNull(movimientos.Single(m => m.Tipo == TipoMovimiento.Venta).VentaId);
    }

    [FactConPostgres]
    public async Task Editar_sin_stock_anterior_no_toca_el_inventario()
    {
        var producto = await CrearProductoAsync(stock: 7m);
        await VenderAsync(producto, 1m);

        var guardado = await ActualizarAsync(producto, stock: 999m, stockAnterior: null, version: null);

        Assert.Equal(6m, guardado.Stock);
    }

    [FactConPostgres]
    public async Task Editar_con_una_version_vieja_responde_409_sin_guardar()
    {
        var producto = await CrearProductoAsync(stock: 0m);
        await ActualizarAsync(producto with { Nombre = "Primer cambio" }, stock: 0m, stockAnterior: 0m, producto.Version);

        // Otro administrador tenía abierta la versión anterior.
        var respuesta = await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}",
            Guardar(producto with { Nombre = "Segundo cambio" }, 0m, 0m, producto.Version));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Contains(Problemas.ProductoModificado, await respuesta.Content.ReadAsStringAsync());
        var actual = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}");
        Assert.Equal("Primer cambio", actual!.Nombre);
    }

    [FactConPostgres]
    public async Task Vender_no_cambia_la_version_del_producto()
    {
        var producto = await CrearProductoAsync(stock: 5m);
        await VenderAsync(producto, 1m);

        // La versión que tenía el formulario sigue sirviendo: vender no es "modificar el producto".
        var guardado = await ActualizarAsync(producto with { PrecioVenta = 1200m }, stock: 5m, stockAnterior: 5m, producto.Version);
        Assert.Equal(1200m, guardado.PrecioVenta);
        Assert.Equal(4m, guardado.Stock);
    }

    [FactConPostgres]
    public async Task Ajuste_de_stock_suma_y_queda_en_el_historial()
    {
        var producto = await CrearProductoAsync(stock: 0m);

        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Productos}/{producto.Id}/ajustes-stock",
            new AjusteStockDto(12m, TipoMovimiento.Compra, "Factura 123"));
        respuesta.EnsureSuccessStatusCode();
        var ajustado = (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;

        Assert.Equal(12m, ajustado.Stock);
        var movimiento = Assert.Single(await MovimientosAsync(producto.Id));
        Assert.Equal((TipoMovimiento.Compra, 12m, "Factura 123"), (movimiento.Tipo, movimiento.Cantidad, movimiento.Nota));
    }

    [FactConPostgres]
    public async Task Llegada_con_costo_actualiza_el_costo_y_el_historial_dice_quien_fue()
    {
        var producto = await CrearProductoAsync(stock: 2m);

        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Productos}/{producto.Id}/ajustes-stock",
            new AjusteStockDto(10m, TipoMovimiento.Compra, "Postobón · Factura 9", CostoUnitario: 750m));
        respuesta.EnsureSuccessStatusCode();
        var ajustado = (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;

        Assert.Equal((12m, 750m), (ajustado.Stock, ajustado.Costo));
        Assert.Equal(producto.Version + 1, ajustado.Version);
        var ultimo = (await MovimientosAsync(producto.Id)).First();
        Assert.False(string.IsNullOrEmpty(ultimo.Usuario));

        // En un ajuste (daño, conteo) no se puede cambiar el costo.
        var ajusteConCosto = await Api.PostAsJsonAsync($"{Rutas.Productos}/{producto.Id}/ajustes-stock",
            new AjusteStockDto(-1m, TipoMovimiento.Ajuste, CostoUnitario: 500m));
        Assert.Equal(HttpStatusCode.BadRequest, ajusteConCosto.StatusCode);
    }

    [FactConPostgres]
    public async Task Un_producto_sin_ventas_se_elimina_y_uno_vendido_no()
    {
        var sinVentas = await CrearProductoAsync(stock: 5m);
        var vendido = await CrearProductoAsync(stock: 5m);
        await VenderAsync(vendido, 1m);

        var borrado = await Api.DeleteAsync($"{Rutas.Productos}/{sinVentas.Id}/definitivo");
        var conVentas = await Api.DeleteAsync($"{Rutas.Productos}/{vendido.Id}/definitivo");

        Assert.Equal(HttpStatusCode.NoContent, borrado.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.GetAsync($"{Rutas.Productos}/{sinVentas.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conVentas.StatusCode);
        Assert.Contains(Problemas.ProductoConVentas, await conVentas.Content.ReadAsStringAsync());
    }

    [FactConPostgres]
    public async Task Ajuste_de_tipo_venta_o_de_producto_inexistente_se_rechaza()
    {
        var producto = await CrearProductoAsync(stock: 0m);

        var tipoVenta = await Api.PostAsJsonAsync($"{Rutas.Productos}/{producto.Id}/ajustes-stock",
            new AjusteStockDto(1m, TipoMovimiento.Venta));
        var noExiste = await Api.PostAsJsonAsync($"{Rutas.Productos}/999999/ajustes-stock", new AjusteStockDto(1m));

        Assert.Equal(HttpStatusCode.BadRequest, tipoVenta.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private async Task<ProductoDto> CrearProductoAsync(decimal stock)
    {
        var codigo = "P" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, 1000m, 600m, 0m, stock));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private async Task VenderAsync(ProductoDto producto, decimal cantidad)
    {
        var total = producto.PrecioVenta * cantidad;
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja,
            [new LineaVentaDto(producto.Id, cantidad)],
            [new PagoDto(MetodoPago.Efectivo, total)],
            total));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
    }

    private async Task<ProductoDto> ActualizarAsync(ProductoDto producto, decimal stock, decimal? stockAnterior, int? version)
    {
        var respuesta = await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}",
            Guardar(producto, stock, stockAnterior, version));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private static GuardarProductoDto Guardar(ProductoDto p, decimal stock, decimal? stockAnterior, int? version) =>
        new(p.CodigoBarras, p.Nombre, p.PrecioVenta, p.Costo, p.PorcentajeIva, stock, p.Activo, stockAnterior, version);

    private async Task<List<MovimientoInventarioDto>> MovimientosAsync(int productoId) =>
        (await Api.GetFromJsonAsync<List<MovimientoInventarioDto>>($"{Rutas.Productos}/{productoId}/movimientos"))!;
}
