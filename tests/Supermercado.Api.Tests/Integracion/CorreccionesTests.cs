using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Casos de la revisión de errores: nada se vende ni se registra en $0 o con cantidad 0, no se crean productos
/// en $0 (ni a mano ni importando) y las ventas en espera conservan su cliente.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class CorreccionesTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Una_venta_en_cero_por_descuento_del_100_se_rechaza_con_mensaje_claro()
    {
        var producto = await CrearProductoAsync(1_000m);
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja,
            [new LineaVentaDto(producto.Id, 1m, new DescuentoDto(TipoDescuento.Porcentaje, 100m))],
            [new PagoDto(MetodoPago.Efectivo, 1m)], 0m));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Contains("$0", await respuesta.Content.ReadAsStringAsync());
    }

    [FactConPostgres]
    public async Task Cantidad_cero_no_se_vende()
    {
        var producto = await CrearProductoAsync(1_000m);
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja, [new LineaVentaDto(producto.Id, 0m)],
            [new PagoDto(MetodoPago.Efectivo, 1_000m)], 0m));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Pago_en_cero_no_se_acepta()
    {
        var producto = await CrearProductoAsync(1_000m);
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja, [new LineaVentaDto(producto.Id, 1m)],
            [new PagoDto(MetodoPago.Efectivo, 0m)], 1_000m));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task No_se_crea_un_producto_en_cero()
    {
        var codigo = "Z" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Gratis", 0m, 0m, 19m, 0m));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Importar_una_fila_con_precio_cero_es_un_error()
    {
        var codigo = "Z" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Productos}/importar", new ImportarProductosDto(
            [new FilaImportacionDto(2, codigo, "Gratis", 0m, null, 19m, null, null)], SoloRevisar: true));
        var resultado = (await respuesta.Content.ReadFromJsonAsync<ResultadoImportacionDto>())!;

        var fila = Assert.Single(resultado.Filas);
        Assert.Equal(AccionImportacion.Error, fila.Accion);
        Assert.Contains("$0", fila.Detalle);
    }

    [FactConPostgres]
    public async Task La_venta_en_espera_conserva_el_cliente()
    {
        var producto = await CrearProductoAsync(1_000m);
        var cliente = await (await Api.PostAsJsonAsync(Rutas.Clientes, new GuardarClienteDto(
                TipoDocumento.CedulaCiudadania, Random.Shared.NextInt64(1_000_000_000, 9_999_999_999).ToString(), "Cliente en espera")))
            .Content.ReadFromJsonAsync<ClienteDto>();

        var guardada = await (await Api.PostAsJsonAsync(Rutas.VentasEnEspera, new GuardarVentaEnEsperaDto(
                55, "Venta 2", [new LineaVentaDto(producto.Id, 1m)], cliente!.Id)))
            .Content.ReadFromJsonAsync<VentaEnEsperaDto>();
        try
        {
            Assert.Equal(cliente.Id, guardada!.ClienteId);
            var leida = (await Api.GetFromJsonAsync<List<VentaEnEsperaDto>>($"{Rutas.VentasEnEspera}?numeroCaja=55"))!
                .Single(v => v.Id == guardada.Id);
            Assert.Equal(cliente.Id, leida.ClienteId);
        }
        finally
        {
            await Api.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada!.Id}");
        }
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio)
    {
        var codigo = "Z" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, precio, 500m, 19m, 50m));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
