using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

[Collection(ColeccionPostgres.Nombre)]
public sealed class GranelYComunTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Granel_sin_plu_aparece_en_el_filtro_y_solo_el_granel_mueve_inventario_al_cobrar_y_anular()
    {
        var prefijo = Guid.NewGuid().ToString("N")[..10];
        var queso = await CrearProductoAsync(new GuardarProductoDto(prefijo + "Q", prefijo + " Queso",
            22_000m, 10_000m, 0m, 10m, EsGranel: true));
        var unidad = await CrearProductoAsync(new GuardarProductoDto(prefijo + "U", prefijo + " Por unidad",
            2000m, 1000m, 0m, 15m));
        var filtrados = await Api.GetFromJsonAsync<List<ProductoDto>>($"{Rutas.Productos}?granel=true&buscar={prefijo}");
        Assert.Equal(queso.Id, Assert.Single(filtrados!).Id);
        Assert.Null(queso.CodigoBalanza);

        var comun = new ProductoComunDto("Bolsa de hielo", 2500m, 0m);
        LineaVentaDto[] lineas = [new(queso.Id, 0.755m), new(0, 2m, Comun: comun)];
        var datos = new RegistrarVentaDto(Guid.NewGuid(), ServidorDePrueba.NumeroCaja, lineas,
            [new PagoDto(MetodoPago.Efectivo, 21_610m)], 21_610m);

        var registrar = await Api.PostAsJsonAsync(Rutas.Ventas, datos);
        Assert.Equal(HttpStatusCode.Created, registrar.StatusCode);
        var venta = (await registrar.Content.ReadFromJsonAsync<VentaDto>())!;
        Assert.Contains(venta.Lineas, l => l.ProductoId == 0 && l.Nombre == comun.Nombre && l.Total == 5000m);
        Assert.Contains(venta.Lineas, l => l.ProductoId == queso.Id && l.Cantidad == 0.755m);
        Assert.Equal(9.245m, (await LeerProductoAsync(queso)).Stock);
        Assert.Equal(15m, (await LeerProductoAsync(unidad)).Stock);

        var repetido = await Api.PostAsJsonAsync(Rutas.Ventas, datos);
        Assert.Equal(venta.Id, (await repetido.Content.ReadFromJsonAsync<VentaDto>())!.Id);
        Assert.Equal(9.245m, (await LeerProductoAsync(queso)).Stock);

        var fecha = DateOnly.FromDateTime(venta.FechaHora.LocalDateTime);
        var reporte = await Api.GetFromJsonAsync<ReporteVentasDto>(
            $"{Rutas.Reportes}/ventas?desde={fecha.AddDays(-1):yyyy-MM-dd}&hasta={fecha.AddDays(1):yyyy-MM-dd}");
        Assert.Contains(reporte!.Productos, p => p.ProductoId == 0 && p.Nombre == ProductoComunDto.NombrePorDefecto
            && p.Total >= 5000m && p.Ganancia == 0m);
        Assert.Contains(reporte.Productos, p => p.ProductoId == queso.Id && p.Ganancia == 9060m);

        (await Api.PostAsJsonAsync($"{Rutas.Ventas}/{venta.Id}/anular", new AnularVentaDto("Comprobación de inventario")))
            .EnsureSuccessStatusCode();
        Assert.Equal(10m, (await LeerProductoAsync(queso)).Stock);
        Assert.Equal(15m, (await LeerProductoAsync(unidad)).Stock);
    }

    [FactConPostgres]
    public async Task La_venta_en_espera_conserva_la_descripcion_precio_e_iva_del_producto_comun()
    {
        var comun = new ProductoComunDto("Domicilio", 3000m, 19m);
        var datos = new GuardarVentaEnEsperaDto(78, "Prueba producto común", [new(0, 1m, Comun: comun)]);
        var respuesta = await Api.PostAsJsonAsync(Rutas.VentasEnEspera, datos);
        respuesta.EnsureSuccessStatusCode();
        var guardada = (await respuesta.Content.ReadFromJsonAsync<VentaEnEsperaDto>())!;
        try
        {
            var lista = await Api.GetFromJsonAsync<List<VentaEnEsperaDto>>($"{Rutas.VentasEnEspera}?numeroCaja=78");
            var recuperada = Assert.Single(lista!, v => v.Id == guardada.Id);
            Assert.Equal(comun, Assert.Single(recuperada.Lineas).Comun);
            Assert.Equal(3000m, recuperada.TotalAproximado);
        }
        finally
        {
            (await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada.Id}")).EnsureSuccessStatusCode();
        }
    }

    private async Task<ProductoDto> CrearProductoAsync(GuardarProductoDto datos)
    {
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos, datos);
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private async Task<ProductoDto> LeerProductoAsync(ProductoDto producto) =>
        (await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}"))!;
}
