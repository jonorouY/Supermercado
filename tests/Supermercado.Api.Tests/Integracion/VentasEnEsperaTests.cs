using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Ventas en espera: se guardan en el servidor, se ven desde cualquier caja y solo una caja puede retomarlas.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class VentasEnEsperaTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Se_guarda_con_nota_productos_descuento_y_total_con_precios_de_hoy()
    {
        var producto = await CrearProductoAsync(precio: 2_000m);
        var datos = new GuardarVentaEnEsperaDto(7, "  señora del arroz  ",
        [
            new LineaVentaDto(producto.Id, 3m, new DescuentoDto(TipoDescuento.Porcentaje, 10m)),
        ]);

        var respuesta = await Api.PostAsJsonAsync(Rutas.VentasEnEspera, datos);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var guardada = (await respuesta.Content.ReadFromJsonAsync<VentaEnEsperaDto>())!;

        Assert.Equal("señora del arroz", guardada.Nota);
        Assert.Equal(7, guardada.NumeroCaja);
        Assert.Equal(5_400m, guardada.TotalAproximado); // 3 × 2.000 − 10 %
        var linea = Assert.Single(guardada.Lineas);
        Assert.Equal(producto.Nombre, linea.Nombre);
        Assert.Equal(new DescuentoDto(TipoDescuento.Porcentaje, 10m), linea.Descuento);

        // Si el precio cambia, la lista muestra el total nuevo.
        (await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}",
            new GuardarProductoDto(producto.CodigoBarras, producto.Nombre, 3_000m, 600m, 19m, producto.Stock,
                Version: producto.Version))).EnsureSuccessStatusCode();
        var deLaCaja = await Api.GetFromJsonAsync<List<VentaEnEsperaDto>>($"{Rutas.VentasEnEspera}?numeroCaja=7");
        Assert.Equal(8_100m, deLaCaja!.Single(v => v.Id == guardada.Id).TotalAproximado);

        await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada.Id}");
    }

    [FactConPostgres]
    public async Task Solo_una_caja_puede_retomarla()
    {
        var producto = await CrearProductoAsync(precio: 1_000m);
        var guardada = await GuardarAsync(8, producto);

        Assert.Contains(await TodasAsync(), v => v.Id == guardada.Id);

        var primera = await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada.Id}");
        var segunda = await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada.Id}");

        Assert.Equal(HttpStatusCode.NoContent, primera.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, segunda.StatusCode);
        Assert.DoesNotContain(await TodasAsync(), v => v.Id == guardada.Id);
    }

    [FactConPostgres]
    public async Task Filtra_por_caja()
    {
        var producto = await CrearProductoAsync(precio: 1_000m);
        var deLa9 = await GuardarAsync(9, producto);
        var deLa10 = await GuardarAsync(10, producto);
        try
        {
            var soloLa9 = (await Api.GetFromJsonAsync<List<VentaEnEsperaDto>>($"{Rutas.VentasEnEspera}?numeroCaja=9"))!;
            Assert.Contains(soloLa9, v => v.Id == deLa9.Id);
            Assert.DoesNotContain(soloLa9, v => v.Id == deLa10.Id);
        }
        finally
        {
            await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{deLa9.Id}");
            await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{deLa10.Id}");
        }
    }

    [FactConPostgres]
    public async Task Sin_productos_o_con_producto_inexistente_se_rechaza()
    {
        var vacia = await Api.PostAsJsonAsync(Rutas.VentasEnEspera, new GuardarVentaEnEsperaDto(1, null, []));
        Assert.Equal(HttpStatusCode.BadRequest, vacia.StatusCode);

        var inexistente = await Api.PostAsJsonAsync(Rutas.VentasEnEspera,
            new GuardarVentaEnEsperaDto(1, null, [new LineaVentaDto(999_999_999, 1m)]));
        Assert.Equal(HttpStatusCode.BadRequest, inexistente.StatusCode);
    }

    [FactConPostgres]
    public async Task Sin_sesion_no_se_puede_ver()
    {
        var respuesta = await servidor.CrearClienteSinSesion().GetAsync(Rutas.VentasEnEspera);
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private async Task<List<VentaEnEsperaDto>> TodasAsync() =>
        (await Api.GetFromJsonAsync<List<VentaEnEsperaDto>>(Rutas.VentasEnEspera))!;

    private async Task<VentaEnEsperaDto> GuardarAsync(int caja, ProductoDto producto)
    {
        var respuesta = await Api.PostAsJsonAsync(Rutas.VentasEnEspera,
            new GuardarVentaEnEsperaDto(caja, null, [new LineaVentaDto(producto.Id, 1m)]));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaEnEsperaDto>())!;
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio)
    {
        var codigo = "E" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, precio, 600m, 19m, 100m));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
