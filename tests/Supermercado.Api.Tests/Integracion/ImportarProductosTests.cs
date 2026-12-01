using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Importar productos: la vista previa no guarda, se crean los nuevos y se actualizan los existentes sin tocar su inventario.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class ImportarProductosTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Revisar_no_guarda_e_importar_crea_y_actualiza()
    {
        var existente = await CrearAsync(precio: 2000m, stock: 10m);
        var nuevo = "I" + Guid.NewGuid().ToString("N")[..12];
        FilaImportacionDto[] filas =
        [
            new(2, existente.CodigoBarras, null, 2500m, null, null, Stock: 99m, StockMinimo: 3m), // cambia precio y mínimo
            new(3, nuevo, "Producto importado", 4000m, 3000m, 19m, Stock: 7m, StockMinimo: null),
            new(4, nuevo, "Repetido", 1000m, null, 19m, null, null),       // código repetido en el archivo
            new(5, "I" + Guid.NewGuid().ToString("N")[..12], "Sin IVA", 1000m, null, null, null, null), // nuevo sin IVA
            new(6, "", "Sin código", 1000m, null, 19m, null, null),
        ];

        var revision = await ImportarAsync(filas, soloRevisar: true);
        Assert.False(revision.Guardado);
        Assert.Equal((1, 1, 3), (revision.Crear, revision.Actualizar, revision.Errores));
        Assert.Contains("Precio: $2.000 → $2.500", revision.Filas.Single(f => f.NumeroFila == 2).Detalle);
        Assert.Contains("inventario no se cambia", revision.Filas.Single(f => f.NumeroFila == 2).Detalle);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.GetAsync($"{Rutas.Productos}/codigo/{nuevo}")).StatusCode);

        var resultado = await ImportarAsync(filas, soloRevisar: false);
        Assert.True(resultado.Guardado);

        var actualizado = (await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{existente.Id}"))!;
        Assert.Equal(2500m, actualizado.PrecioVenta);
        Assert.Equal(3m, actualizado.StockMinimo);
        Assert.Equal(10m, actualizado.Stock);          // el inventario de un existente no se toca
        Assert.Equal(existente.Nombre, actualizado.Nombre); // nombre vacío = no cambiar
        Assert.Equal(existente.Version + 1, actualizado.Version);

        // Un producto nuevo empieza con inventario 0 aunque el archivo traiga otro número.
        var creado = (await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/codigo/{nuevo}"))!;
        Assert.Equal(("Producto importado", 4000m, 3000m, 19m, 0m), (creado.Nombre, creado.PrecioVenta, creado.Costo, creado.PorcentajeIva, creado.Stock));
        Assert.Contains("empieza en 0", revision.Filas.Single(f => f.NumeroFila == 3).Detalle);
        var movimientos = await Api.GetFromJsonAsync<List<MovimientoInventarioDto>>($"{Rutas.Productos}/{creado.Id}/movimientos");
        Assert.Empty(movimientos!);

        // Importar el mismo archivo otra vez: ya está todo al día.
        var otraVez = await ImportarAsync(filas[..2], soloRevisar: true);
        Assert.Equal(2, otraVez.SinCambios);
    }

    [FactConPostgres]
    public async Task Archivo_vacio_se_rechaza()
    {
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Productos}/importar", new ImportarProductosDto([], SoloRevisar: true));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    private async Task<ResultadoImportacionDto> ImportarAsync(IReadOnlyList<FilaImportacionDto> filas, bool soloRevisar)
    {
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Productos}/importar", new ImportarProductosDto(filas, soloRevisar));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ResultadoImportacionDto>())!;
    }

    private async Task<ProductoDto> CrearAsync(decimal precio, decimal stock)
    {
        var codigo = "E" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Existente " + codigo, precio, 1000m, 0m, stock));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
