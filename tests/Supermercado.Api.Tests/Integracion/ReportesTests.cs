using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Reportes de ventas: totales coherentes, ganancia con el costo del momento de la venta, anuladas aparte.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class ReportesTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.Now);

    [FactConPostgres]
    public async Task La_ganancia_usa_el_costo_que_tenia_el_producto_al_venderlo()
    {
        var producto = await CrearProductoAsync(precio: 1000m, costo: 600m);
        await VenderAsync(producto, 3m);

        // Después de vender, el costo sube: la ganancia de esa venta no debe cambiar.
        (await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}", new GuardarProductoDto(
            producto.CodigoBarras, producto.Nombre, producto.PrecioVenta, 800m, producto.PorcentajeIva, producto.Stock))).EnsureSuccessStatusCode();

        var anulada = await VenderAsync(producto, 1m);
        (await Api.PostAsJsonAsync($"{Rutas.Ventas}/{anulada.Id}/anular", new AnularVentaDto("Prueba de reportes"))).EnsureSuccessStatusCode();

        var reporte = await ReporteAsync(Hoy, Hoy);

        var fila = Assert.Single(reporte.Productos, p => p.ProductoId == producto.Id);
        Assert.Equal(3m, fila.Cantidad);        // la anulada no cuenta
        Assert.Equal(3000m, fila.Total);
        // La ganancia es sin IVA (19 %): lo vendido sin IVA menos el costo.
        Assert.InRange(fila.TotalSinIva, 2521m, 2522m);
        Assert.Equal(fila.TotalSinIva - 3 * 600m, fila.Ganancia);
        Assert.True(reporte.CantidadAnuladas >= 1);
    }

    [FactConPostgres]
    public async Task Los_totales_cuadran_entre_si()
    {
        await VenderAsync(await CrearProductoAsync(precio: 2500m, costo: 1000m, iva: 5m), 2m);

        var r = await ReporteAsync(Hoy.AddDays(-1), Hoy);

        Assert.True(r.CantidadVentas > 0);
        Assert.Equal(r.TotalVentas, r.PorDia.Sum(d => d.Total));
        Assert.Equal(r.CantidadVentas, r.PorDia.Sum(d => d.CantidadVentas));
        Assert.Equal(r.TotalVentas, r.PorCajero.Sum(c => c.Total));
        Assert.Equal(r.TotalVentas, r.PorIva.Sum(i => i.Total));
        Assert.Equal(r.TotalIva, r.PorIva.Sum(i => i.Iva));
        Assert.Equal(r.TotalVentas, r.PorMetodoPago.Sum(m => m.Total)); // las pruebas pagan exacto
        Assert.Equal(r.Subtotal - r.CostoTotal, r.Ganancia); // sin IVA
        Assert.Equal(r.Ganancia, r.PorDia.Sum(d => d.Ganancia));
        Assert.Contains(r.PorCajero, c => c.Cajero == "Administrador de pruebas");

        // Datos nuevos de la pantalla de reportes: por hora, medios por cajero y productos sin ventas.
        Assert.NotNull(r.PorHora);
        Assert.Equal(r.TotalVentas, r.PorHora!.Sum(h => h.Total));
        Assert.Equal(r.CantidadVentas, r.PorHora.Sum(h => h.CantidadVentas));
        Assert.All(r.PorHora, h => Assert.InRange(h.Hora, 0, 23));
        Assert.Equal(r.TotalVentas, r.PorCajero.Sum(c => c.PorMetodoPago!.Sum(m => m.Total)));
        Assert.All(r.PorCajero, c => Assert.NotNull(c.NumeroCaja));
    }

    [FactConPostgres]
    public async Task Un_producto_activo_sin_ventas_sale_en_el_reporte()
    {
        var vendido = await CrearProductoAsync(precio: 1800m, costo: 900m, iva: 19m);
        var quieto = await CrearProductoAsync(precio: 2200m, costo: 1000m, iva: 19m);
        await VenderAsync(vendido, 1m);

        var r = await ReporteAsync(Hoy, Hoy);

        Assert.True(r.ProductosSinVentas >= 1);
        Assert.NotNull(r.EjemplosSinVentas);
        Assert.True(r.EjemplosSinVentas!.Count <= r.ProductosSinVentas);
        Assert.DoesNotContain(r.Productos, p => p.ProductoId == quieto.Id);
    }

    [FactConPostgres]
    public async Task Las_ventas_se_agrupan_por_categoria()
    {
        var categoria = "Reporte " + Guid.NewGuid().ToString("N")[..6];
        var gaseosa = await CrearProductoAsync(precio: 2000m, costo: 1200m, categoria: categoria);
        var jugo = await CrearProductoAsync(precio: 3000m, costo: 2000m, categoria: categoria);
        await VenderAsync(gaseosa, 2m);
        await VenderAsync(jugo, 1m);
        await VenderAsync(await CrearProductoAsync(precio: 500m, costo: 300m), 1m); // sin categoría

        var r = await ReporteAsync(Hoy, Hoy);

        Assert.NotNull(r.PorCategoria);
        var fila = Assert.Single(r.PorCategoria!, c => c.Nombre == categoria);
        Assert.NotNull(fila.CategoriaId);
        Assert.Equal(2, fila.Productos);
        Assert.Equal(3m, fila.Cantidad);
        Assert.Equal(7000m, fila.Total);
        Assert.True(fila.TotalSinIva < 7000m); // tienen IVA 19 %
        Assert.Equal(fila.TotalSinIva - (2 * 1200m + 2000m), fila.Ganancia);
        Assert.Contains(r.PorCategoria!, c => c.CategoriaId == null && c.Nombre == VentasPorCategoriaDto.SinCategoria);

        // Todas las categorías juntas suman lo vendido.
        Assert.Equal(r.TotalVentas, r.PorCategoria!.Sum(c => c.Total));
    }

    [FactConPostgres]
    public async Task Si_el_negocio_no_cobra_iva_la_venta_se_guarda_sin_iva()
    {
        var original = (await Api.GetFromJsonAsync<Supermercado.Contratos.Negocio.DatosNegocioDto>(Rutas.Negocio))!;
        var nombre = string.IsNullOrWhiteSpace(original.Nombre) ? "Negocio de pruebas" : original.Nombre;
        (await Api.PutAsJsonAsync(Rutas.Negocio, original with { Nombre = nombre, CobraIva = false })).EnsureSuccessStatusCode();
        try
        {
            Assert.False((await Api.GetFromJsonAsync<Supermercado.Contratos.Negocio.DatosNegocioDto>(Rutas.Negocio))!.CobraIva);

            var producto = await CrearProductoAsync(precio: 1190m, costo: 700m, iva: 19m);
            var venta = await VenderAsync(producto, 2m);

            // El precio no cambia, pero la venta no lleva IVA.
            Assert.Equal(2380m, venta.Total);
            Assert.Equal(0m, venta.TotalIva);
            Assert.Equal(2380m, venta.Subtotal);
            Assert.All(venta.Lineas, l => Assert.Equal(0m, l.PorcentajeIva));

            // Entonces toda la venta es del negocio: ganancia = lo vendido − costo.
            var reporte = await ReporteAsync(Hoy, Hoy);
            Assert.False(reporte.CobraIva); // el celular y la caja ocultan el IVA de los reportes
            var fila = Assert.Single(reporte.Productos, p => p.ProductoId == producto.Id);
            Assert.Equal(2380m - 2 * 700m, fila.Ganancia);
        }
        finally
        {
            (await Api.PutAsJsonAsync(Rutas.Negocio, original with { Nombre = nombre, CobraIva = true })).EnsureSuccessStatusCode();
        }

        // Con IVA otra vez, las ventas nuevas lo llevan.
        var conIva = await VenderAsync(await CrearProductoAsync(precio: 1190m, costo: 700m, iva: 19m), 1m);
        Assert.Equal(190m, conIva.TotalIva);
        Assert.True((await ReporteAsync(Hoy, Hoy)).CobraIva);
    }

    [FactConPostgres]
    public async Task Rango_invalido_y_cierres()
    {
        var alReves = await Api.GetAsync($"{Rutas.Reportes}/ventas?desde={Hoy:yyyy-MM-dd}&hasta={Hoy.AddDays(-1):yyyy-MM-dd}");
        var muyLargo = await Api.GetAsync($"{Rutas.Reportes}/ventas?desde={Hoy.AddYears(-2):yyyy-MM-dd}&hasta={Hoy:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, alReves.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, muyLargo.StatusCode);

        var cierres = await Api.GetFromJsonAsync<List<CierreResumenDto>>(
            $"{Rutas.Reportes}/cierres?desde={Hoy:yyyy-MM-dd}&hasta={Hoy:yyyy-MM-dd}");
        Assert.NotNull(cierres);
        Assert.All(cierres!, c => Assert.Equal(c.EfectivoContado - c.EfectivoEsperado, c.Diferencia));
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private async Task<ReporteVentasDto> ReporteAsync(DateOnly desde, DateOnly hasta)
    {
        var respuesta = await Api.GetAsync($"{Rutas.Reportes}/ventas?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}");
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ReporteVentasDto>())!;
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio, decimal costo, decimal iva = 19m, string? categoria = null)
    {
        var codigo = "R" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, precio, costo, iva, 100m, Categoria: categoria));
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
