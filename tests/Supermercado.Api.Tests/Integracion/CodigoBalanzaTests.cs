using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>El código de balanza (PLU) de los productos: se guarda sin ceros, no se repite y la caja busca por él.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class CodigoBalanzaTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Se_busca_por_el_codigo_con_o_sin_ceros()
    {
        var plu = NuevoPlu();
        var queso = await CrearAsync("Queso " + plu, plu.PadLeft(6, '0'));
        Assert.Equal(plu, queso.CodigoBalanza); // se guarda sin ceros a la izquierda

        var porCodigo = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/balanza/{plu}");
        var conCeros = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/balanza/{plu.PadLeft(5, '0')}");
        Assert.Equal(queso.Id, porCodigo!.Id);
        Assert.Equal(queso.Id, conCeros!.Id);

        var noExiste = await Api.GetAsync($"{Rutas.Productos}/balanza/999998");
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
    }

    [FactConPostgres]
    public async Task No_se_repite_y_se_puede_quitar()
    {
        var plu = NuevoPlu();
        var primero = await CrearAsync("Carne " + plu, plu);

        // Otro producto con el mismo código: rechazado, diciendo quién lo tiene.
        var repetido = await Api.PostAsJsonAsync(Rutas.Productos, Datos("Pollo " + plu, "0" + plu));
        Assert.Equal(HttpStatusCode.BadRequest, repetido.StatusCode);
        Assert.Contains("Carne " + plu, await repetido.Content.ReadAsStringAsync());

        // Modificar sin enviar el código (null) lo deja igual; vacío lo quita.
        var sinTocar = await Api.PutAsJsonAsync($"{Rutas.Productos}/{primero.Id}",
            new GuardarProductoDto(primero.CodigoBarras, primero.Nombre, 2_000m, 1_000m, 0m, 0m, Version: primero.Version));
        var tras = (await sinTocar.Content.ReadFromJsonAsync<ProductoDto>())!;
        Assert.Equal(plu, tras.CodigoBalanza);

        var quitado = await Api.PutAsJsonAsync($"{Rutas.Productos}/{primero.Id}",
            new GuardarProductoDto(primero.CodigoBarras, primero.Nombre, 2_000m, 1_000m, 0m, 0m, Version: tras.Version, CodigoBalanza: ""));
        Assert.Null((await quitado.Content.ReadFromJsonAsync<ProductoDto>())!.CodigoBalanza);

        // Ya libre, otro producto lo puede usar.
        await CrearAsync("Pollo " + plu, plu);
    }

    [FactConPostgres]
    public async Task Un_codigo_de_balanza_con_letras_se_rechaza()
    {
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos, Datos("Malo", "12a"));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Una_etiqueta_encuentra_el_codigo_de_barras_del_producto_a_granel_sin_plu()
    {
        var codigo = NuevoPlu();
        var datos = new GuardarProductoDto(codigo.PadLeft(6, '0'), "Queso a granel " + codigo,
            22_000m, 16_000m, 0m, 5m, EsGranel: true);
        var creado = await Api.PostAsJsonAsync(Rutas.Productos, datos);
        creado.EnsureSuccessStatusCode();
        var producto = (await creado.Content.ReadFromJsonAsync<ProductoDto>())!;

        var encontrado = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/balanza/{codigo}");
        Assert.Equal(producto.Id, encontrado!.Id);
        Assert.Null(encontrado.CodigoBalanza);

        (await Api.PutAsJsonAsync($"{Rutas.Productos}/{producto.Id}", datos with { EsGranel = false, Version = producto.Version }))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await Api.GetAsync($"{Rutas.Productos}/balanza/{codigo}")).StatusCode);
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private static int _siguiente = 4_000;

    /// <summary>Un código de balanza que ninguna otra prueba usa.</summary>
    private static string NuevoPlu() => Interlocked.Increment(ref _siguiente).ToString();

    private static GuardarProductoDto Datos(string nombre, string? codigoBalanza) =>
        new("B" + Guid.NewGuid().ToString("N")[..12], nombre, 2_000m, 1_000m, 0m, 0m, CodigoBalanza: codigoBalanza);

    private async Task<ProductoDto> CrearAsync(string nombre, string codigoBalanza)
    {
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos, Datos(nombre, codigoBalanza));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
