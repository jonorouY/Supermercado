using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Respaldos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Restaurar una copia deja la base como estaba en ella, y antes guarda una copia de cómo estaba todo.
/// Necesita pg_dump y pg_restore (vienen con PostgreSQL); si no están, la prueba no hace nada.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class RestaurarCopiaTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;

    [FactConPostgres]
    public async Task Restaurar_vuelve_a_como_estaba_y_guarda_lo_de_antes()
    {
        var estado = (await Admin.GetFromJsonAsync<EstadoRespaldosDto>(Rutas.Respaldos))!;
        if (estado.PgDump is null)
            return;

        var antes = await CrearProductoAsync();
        var copia = (await (await Admin.PostAsync(Rutas.Respaldos, null)).Content.ReadFromJsonAsync<ResultadoRespaldoDto>())!;
        Assert.True(copia.Exito, copia.Mensaje);
        await Task.Delay(1100); // los nombres de las copias van por segundo: la de "antes de restaurar" debe ser otra

        var despues = await CrearProductoAsync();

        var respuesta = await Admin.PostAsJsonAsync(Rutas.Respaldos + "/restaurar", new RestaurarCopiaDto(copia.Archivo!));
        var resultado = (await respuesta.Content.ReadFromJsonAsync<ResultadoRespaldoDto>())!;
        Assert.True(resultado.Exito, resultado.Mensaje);

        // La base volvió a la copia: el producto de antes sigue y el de después ya no existe.
        Assert.True((await Admin.GetAsync($"{Rutas.Productos}/codigo/{antes.CodigoBarras}")).IsSuccessStatusCode);
        Assert.False((await Admin.GetAsync($"{Rutas.Productos}/codigo/{despues.CodigoBarras}")).IsSuccessStatusCode);

        // Lo que había antes de restaurar quedó guardado en otra copia.
        var copias = (await Admin.GetFromJsonAsync<EstadoRespaldosDto>(Rutas.Respaldos))!.Copias;
        Assert.Contains(copias, c => c.Nombre == resultado.Archivo);
        Assert.Contains(copias, c => c.Nombre == copia.Archivo);
    }

    [FactConPostgres]
    public async Task Solo_se_restauran_copias_de_la_carpeta()
    {
        foreach (var nombre in new[] { "no_existe.backup", @"..\..\otra.backup", "" })
        {
            var respuesta = await Admin.PostAsJsonAsync(Rutas.Respaldos + "/restaurar", new RestaurarCopiaDto(nombre));
            var resultado = (await respuesta.Content.ReadFromJsonAsync<ResultadoRespaldoDto>())!;
            Assert.False(resultado.Exito);
        }
    }

    private async Task<ProductoDto> CrearProductoAsync()
    {
        var codigo = "R" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Productos, new GuardarProductoDto(codigo, "Copia " + codigo, 1_000m, 500m, 0m, 1m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
