using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Proveedores;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Stock mínimo: se guarda, no se borra si no se envía, y la lista de "stock bajo" trae lo que hay que pedir.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class StockBajoTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Al_vender_hasta_el_minimo_sale_en_stock_bajo()
    {
        var producto = await CrearAsync(stock: 10m, minimo: 5m);
        Assert.Equal(5m, producto.StockMinimo);
        Assert.False(producto.StockBajo);
        Assert.DoesNotContain(await StockBajoAsync(), p => p.Id == producto.Id);

        await VenderAsync(producto, 5m); // queda en 5: igual al mínimo

        var bajos = await StockBajoAsync();
        var fila = Assert.Single(bajos, p => p.Id == producto.Id);
        Assert.True(fila.StockBajo);
    }

    [FactConPostgres]
    public async Task Sin_minimo_nunca_sale_y_editar_sin_enviar_el_minimo_lo_conserva()
    {
        var sinMinimo = await CrearAsync(stock: 0m, minimo: null);
        Assert.Equal(0m, sinMinimo.StockMinimo);
        Assert.DoesNotContain(await StockBajoAsync(), p => p.Id == sinMinimo.Id);

        var conMinimo = await CrearAsync(stock: 20m, minimo: 8m);
        // Una caja vieja (o desactivar/activar) guarda el producto sin enviar el mínimo: no debe borrarse.
        var respuesta = await Api.PutAsJsonAsync($"{Rutas.Productos}/{conMinimo.Id}", new GuardarProductoDto(
            conMinimo.CodigoBarras, "Nombre cambiado", conMinimo.PrecioVenta, conMinimo.Costo, conMinimo.PorcentajeIva, conMinimo.Stock));
        respuesta.EnsureSuccessStatusCode();
        Assert.Equal(8m, (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!.StockMinimo);

        var negativo = await Api.PostAsJsonAsync(Rutas.Productos, new GuardarProductoDto(
            "N" + Guid.NewGuid().ToString("N")[..12], "Negativo", 1000m, 500m, 0m, 0m, StockMinimo: -1m));
        Assert.Equal(HttpStatusCode.BadRequest, negativo.StatusCode);
    }

    [FactConPostgres]
    public async Task El_pedido_muestra_el_proveedor_y_el_promedio_sin_ventas_anuladas()
    {
        using var creado = await Api.PostAsJsonAsync(Rutas.Proveedores, new GuardarProveedorDto("Proveedor para pedido"));
        creado.EnsureSuccessStatusCode();
        var proveedor = (await creado.Content.ReadFromJsonAsync<ProveedorDto>())!;
        var opciones = await Api.GetFromJsonAsync<List<ProveedorOpcionDto>>($"{Rutas.Productos}/proveedores");
        Assert.Contains(opciones!, opcion => opcion.Id == proveedor.Id && opcion.Nombre == proveedor.Nombre);

        var producto = await CrearAsync(stock: 85m, minimo: 60m, proveedor.Id);
        await VenderAsync(producto, 30m);
        var anulada = await VenderAsync(producto, 15m);
        (await Api.PostAsJsonAsync($"{Rutas.Ventas}/{anulada.Id}/anular", new AnularVentaDto("Prueba de pedido"))).EnsureSuccessStatusCode();

        var fila = Assert.Single(await StockBajoAsync(detallePedido: true), p => p.Id == producto.Id);
        Assert.Equal(proveedor.Nombre, fila.Proveedor);
        Assert.Equal(1m, fila.VentaDiaria);

        var edicion = new GuardarProductoDto(producto.CodigoBarras, producto.Nombre, 1000m, 600m, 0m, 0m);
        using var editado = await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}", edicion);
        editado.EnsureSuccessStatusCode();
        Assert.Equal(proveedor.Id, (await editado.Content.ReadFromJsonAsync<ProductoDto>())!.ProveedorId);

        using var eliminado = await Api.DeleteAsync($"{Rutas.Proveedores}/{proveedor.Id}");
        eliminado.EnsureSuccessStatusCode();
        fila = Assert.Single(await StockBajoAsync(detallePedido: true), p => p.Id == producto.Id);
        Assert.Null(fila.ProveedorId);
        Assert.Null(fila.Proveedor);
        Assert.Equal(1m, fila.VentaDiaria);
    }

    private async Task<List<ProductoDto>> StockBajoAsync(bool detallePedido = false) =>
        (await Api.GetFromJsonAsync<List<ProductoDto>>($"{Rutas.Productos}?stockBajo=true&tamano=500&detallePedido={detallePedido}"))!;

    private async Task<ProductoDto> CrearAsync(decimal stock, decimal? minimo, int? proveedorId = null)
    {
        var codigo = "S" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, 1000m, 600m, 0m, stock, StockMinimo: minimo, ProveedorId: proveedorId));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private async Task<VentaDto> VenderAsync(ProductoDto producto, decimal cantidad)
    {
        var total = producto.PrecioVenta * cantidad;
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja,
            [new LineaVentaDto(producto.Id, cantidad)],
            [new PagoDto(MetodoPago.Efectivo, total)],
            total));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;
    }
}
