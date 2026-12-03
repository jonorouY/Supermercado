using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Proveedores;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// En la caja casi todos escriben sin tildes: "cafe" debe encontrar "Café", "MARIA" a "María", "nuñez" a "Núñez".
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class BusquedaSinTildesTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Los_productos_se_encuentran_con_o_sin_tildes()
    {
        var marca = Marca();
        var codigo = "T" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, $"Café Ñandú Acción {marca}", 1_000m, 500m, 19m, 10m, StockMinimo: 20m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var cafe = (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;

        foreach (var busqueda in new[] { $"cafe nandu accion {marca}", $"CAFÉ ÑANDÚ ACCIÓN {marca}", $"Ñandu Accion {marca}" })
        {
            var hallados = (await Api.GetFromJsonAsync<List<ProductoDto>>($"{Rutas.Productos}?buscar={Uri.EscapeDataString(busqueda)}"))!;
            Assert.True(hallados.Any(p => p.Id == cafe.Id), $"No encontró «{busqueda}»");
        }

        // También en la lista de "por pedir" (stock bajo), que filtra aparte.
        var porPedir = (await Api.GetFromJsonAsync<List<ProductoDto>>(
            $"{Rutas.Productos}?stockBajo=true&buscar={Uri.EscapeDataString($"accion {marca}")}"))!;
        Assert.Contains(porPedir, p => p.Id == cafe.Id);
    }

    [FactConPostgres]
    public async Task Los_clientes_y_proveedores_se_encuentran_sin_tildes()
    {
        var marca = Marca();
        var cliente = await (await Api.PostAsJsonAsync(Rutas.Clientes,
                new GuardarClienteDto(TipoDocumento.CedulaCiudadania, marca, $"María José Núñez {marca}")))
            .Content.ReadFromJsonAsync<ClienteDto>();
        var proveedor = await (await Api.PostAsJsonAsync(Rutas.Proveedores,
                new GuardarProveedorDto($"Lácteos del Páramo {marca}", Contacto: "Andrés Gómez")))
            .Content.ReadFromJsonAsync<ProveedorDto>();

        var clientes = (await Api.GetFromJsonAsync<List<ClienteDto>>(
            $"{Rutas.Clientes}?buscar={Uri.EscapeDataString($"maria jose nunez {marca}")}"))!;
        var proveedores = (await Api.GetFromJsonAsync<List<ProveedorDto>>(
            $"{Rutas.Proveedores}?buscar={Uri.EscapeDataString($"lacteos del paramo {marca}")}"))!;
        var porContacto = (await Api.GetFromJsonAsync<List<ProveedorDto>>($"{Rutas.Proveedores}?buscar=andres gomez"))!;

        Assert.Contains(clientes, c => c.Id == cliente!.Id);
        Assert.Contains(proveedores, p => p.Id == proveedor!.Id);
        Assert.Contains(porContacto, p => p.Id == proveedor!.Id);
    }

    private static string Marca() => Random.Shared.Next(100_000_000, 999_999_999).ToString();
}
