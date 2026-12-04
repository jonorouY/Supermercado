using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Turnos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// La observación del cierre se escribe en el paso 2, ya viendo el resultado. Es opcional
/// y solo se guarda en un turno cerrado.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class ObservacionCierreTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task La_observacion_se_guarda_despues_de_cerrar_y_puede_quedar_vacia()
    {
        var turnoId = await TurnoActualIdAsync();

        // Con el turno abierto todavía no hay cierre que comentar.
        var abierto = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/observaciones", new ObservacionCierreDto("Algo"));
        Assert.Equal(HttpStatusCode.Conflict, abierto.StatusCode);

        // Un conteo raro para que no cuadre: aun así la observación es opcional.
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/cerrar", new CerrarTurnoDto(987_654m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());

        try
        {
            // La apertura puede reutilizar el efectivo contado en el último cierre de la caja.
            var cerrado = (await respuesta.Content.ReadFromJsonAsync<TurnoDto>())!;
            var actual = await Api.GetFromJsonAsync<TurnoActualDto>($"{Rutas.Turnos}/actual?numeroCaja={ServidorDePrueba.NumeroCaja}");
            Assert.Null(actual!.TurnoDeEstaCaja);
            var ultimo = Assert.IsType<UltimoCierreDto>(actual.UltimoCierreDeEstaCaja);
            Assert.Equal(cerrado.BaseInicial, ultimo.BaseInicial);
            Assert.Equal(987_654m, ultimo.EfectivoContado);
            Assert.Equal(cerrado.Diferencia, ultimo.Diferencia);

            var guardada = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/observaciones",
                new ObservacionCierreDto("  Error al dar un cambio. "));
            Assert.True(guardada.IsSuccessStatusCode, await guardada.Content.ReadAsStringAsync());
            Assert.Equal("Error al dar un cambio.", (await guardada.Content.ReadFromJsonAsync<TurnoDto>())!.Observaciones);

            var vacia = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/observaciones", new ObservacionCierreDto("  "));
            Assert.True(vacia.IsSuccessStatusCode, await vacia.Content.ReadAsStringAsync());
            Assert.Null((await vacia.Content.ReadFromJsonAsync<TurnoDto>())!.Observaciones);

            var larga = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/observaciones",
                new ObservacionCierreDto(new string('x', CerrarTurnoDto.MaximoObservaciones + 1)));
            Assert.Equal(HttpStatusCode.BadRequest, larga.StatusCode);
        }
        finally
        {
            (await Api.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(ServidorDePrueba.NumeroCaja, 0m))).EnsureSuccessStatusCode();
        }
    }

    private async Task<long> TurnoActualIdAsync()
    {
        var actual = await Api.GetFromJsonAsync<TurnoActualDto>($"{Rutas.Turnos}/actual?numeroCaja={ServidorDePrueba.NumeroCaja}");
        return actual!.TurnoDelUsuario!.Id;
    }
}
