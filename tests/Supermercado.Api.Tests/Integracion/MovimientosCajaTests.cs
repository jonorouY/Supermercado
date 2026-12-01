using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Turnos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Retiros, gastos e ingresos de caja: se guardan en el turno y entran en el efectivo esperado del cierre.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class MovimientosCajaTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Registrar_y_listar_movimientos()
    {
        var turnoId = await TurnoActualIdAsync();

        var gasto = await RegistrarAsync(turnoId, new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Gasto, 35_000m, "  Pago a Postobón "));

        Assert.Equal("Pago a Postobón", gasto.Concepto);
        Assert.Equal("Administrador de pruebas", gasto.RegistradoPor);

        var lista = (await Api.GetFromJsonAsync<List<MovimientoCajaDto>>($"{Rutas.Turnos}/{turnoId}/movimientos"))!;
        Assert.Contains(lista, m => m.Id == gasto.Id && m.Tipo == TipoMovimientoCaja.Gasto && m.Valor == 35_000m);
    }

    [FactConPostgres]
    public async Task Datos_invalidos_o_turno_inexistente_se_rechazan()
    {
        var turnoId = await TurnoActualIdAsync();

        var sinValor = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/movimientos",
            new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Retiro, 0m, "Caja fuerte"));
        var sinConcepto = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/movimientos",
            new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Retiro, 1000m, " "));
        var noExiste = await Api.PostAsJsonAsync($"{Rutas.Turnos}/999999999/movimientos",
            new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Retiro, 1000m, "Caja fuerte"));

        Assert.Equal(HttpStatusCode.BadRequest, sinValor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinConcepto.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
    }

    [FactConPostgres]
    public async Task El_cierre_resta_retiros_y_gastos_y_suma_ingresos()
    {
        var turnoId = await TurnoActualIdAsync();
        await RegistrarAsync(turnoId, new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Ingreso, 50_000m, "Sencillo para cambio"));
        await RegistrarAsync(turnoId, new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Retiro, 20_000m, "Caja fuerte"));
        await RegistrarAsync(turnoId, new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Gasto, 5_000m, "Bolsas de basura"));

        var movimientos = (await Api.GetFromJsonAsync<List<MovimientoCajaDto>>($"{Rutas.Turnos}/{turnoId}/movimientos"))!;
        var ingresos = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Ingreso).Sum(m => m.Valor);
        var retiros = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Retiro).Sum(m => m.Valor);
        var gastos = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Gasto).Sum(m => m.Valor);

        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/cerrar", new CerrarTurnoDto(0m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var cierre = (await respuesta.Content.ReadFromJsonAsync<TurnoDto>())!;

        try
        {
            var ventasEfectivo = cierre.PorMetodoPago.Where(m => m.MetodoPago == Contratos.Ventas.MetodoPago.Efectivo).Sum(m => m.Total);
            Assert.Equal(ingresos, cierre.TotalIngresos);
            Assert.Equal(retiros, cierre.TotalRetiros);
            Assert.Equal(gastos, cierre.TotalGastos);
            Assert.Equal(cierre.BaseInicial + ventasEfectivo + ingresos - retiros - gastos, cierre.EfectivoEsperado);

            // Con el turno cerrado ya no se pueden registrar movimientos.
            var tarde = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/movimientos",
                new RegistrarMovimientoCajaDto(TipoMovimientoCaja.Retiro, 1000m, "Muy tarde"));
            Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);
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

    private async Task<MovimientoCajaDto> RegistrarAsync(long turnoId, RegistrarMovimientoCajaDto datos)
    {
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/movimientos", datos);
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<MovimientoCajaDto>())!;
    }
}
