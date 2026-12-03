using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Anular una venta devuelve el inventario, la saca del cierre de caja y no se puede hacer dos veces
/// ni sobre un turno ya cerrado.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class AnulacionTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Anular_devuelve_el_inventario_y_queda_en_el_historial()
    {
        var producto = await CrearProductoAsync(stock: 10m);
        var venta = await VenderAsync(producto, 3m);

        var anulada = await AnularAsync(venta.Id, "El cliente no la llevó");

        Assert.True(anulada.Anulada);
        Assert.Equal("El cliente no la llevó", anulada.MotivoAnulacion);
        Assert.Equal(10m, (await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}"))!.Stock);

        var movimientos = await Api.GetFromJsonAsync<List<MovimientoInventarioDto>>($"{Rutas.Productos}/{producto.Id}/movimientos");
        var devolucion = Assert.Single(movimientos!, m => m.Tipo == TipoMovimiento.Anulacion);
        Assert.Equal(3m, devolucion.Cantidad);
        Assert.Equal(venta.Id, devolucion.VentaId);

        var delTurno = await Api.GetFromJsonAsync<List<VentaResumenDto>>($"{Rutas.Ventas}?turnoId={await TurnoActualIdAsync()}");
        Assert.True(delTurno!.Single(v => v.Id == venta.Id).Anulada);
    }

    [FactConPostgres]
    public async Task No_se_puede_anular_dos_veces_ni_sin_motivo()
    {
        var venta = await VenderAsync(await CrearProductoAsync(stock: 5m), 1m);

        var sinMotivo = await Api.PostAsJsonAsync($"{Rutas.Ventas}/{venta.Id}/anular", new AnularVentaDto("  "));
        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);

        await AnularAsync(venta.Id, "Error al cobrar");
        var otraVez = await Api.PostAsJsonAsync($"{Rutas.Ventas}/{venta.Id}/anular", new AnularVentaDto("Error al cobrar"));
        Assert.Equal(HttpStatusCode.Conflict, otraVez.StatusCode);

        var noExiste = await Api.PostAsJsonAsync($"{Rutas.Ventas}/999999999/anular", new AnularVentaDto("No existe"));
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
    }

    [FactConPostgres]
    public async Task La_venta_anulada_no_cuenta_en_el_cierre_y_despues_ya_no_se_puede_anular()
    {
        var producto = await CrearProductoAsync(stock: 100m);
        var vigente = await VenderAsync(producto, 2m);
        var anulada = await VenderAsync(producto, 5m);
        await AnularAsync(anulada.Id, "Se cobró dos veces");

        var turnoId = await TurnoActualIdAsync();
        var ventas = (await Api.GetFromJsonAsync<List<VentaResumenDto>>($"{Rutas.Ventas}?turnoId={turnoId}"))!;
        var totalVigentes = ventas.Where(v => !v.Anulada).Sum(v => v.Total);
        var movimientosCaja = (await Api.GetFromJsonAsync<List<MovimientoCajaDto>>($"{Rutas.Turnos}/{turnoId}/movimientos"))!;
        var netoMovimientos = movimientosCaja.Sum(m => m.Tipo.Signo() * m.Valor);

        // Todas las ventas de las pruebas se pagan exacto en efectivo y la base es 0: en la caja debe
        // haber lo de las ventas vigentes más los ingresos y menos los retiros/gastos de otras pruebas.
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/cerrar",
            new CerrarTurnoDto(totalVigentes + netoMovimientos));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var cierre = (await respuesta.Content.ReadFromJsonAsync<TurnoDto>())!;

        try
        {
            Assert.Equal(totalVigentes, cierre.TotalVentas);
            Assert.Equal(ventas.Count(v => !v.Anulada), cierre.CantidadVentas);
            Assert.Equal(ventas.Count(v => v.Anulada), cierre.CantidadAnuladas);
            Assert.Equal(ventas.Where(v => v.Anulada).Sum(v => v.Total), cierre.TotalAnulado);
            Assert.Equal(0m, cierre.Diferencia);

            // Con el turno cerrado, el cuadre ya no se puede cambiar.
            var tarde = await Api.PostAsJsonAsync($"{Rutas.Ventas}/{vigente.Id}/anular", new AnularVentaDto("Muy tarde"));
            Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);
        }
        finally
        {
            // Las demás pruebas necesitan un turno abierto.
            (await Api.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(ServidorDePrueba.NumeroCaja, 0m))).EnsureSuccessStatusCode();
        }
    }

    [FactConPostgres]
    public async Task La_lista_del_turno_trae_cuanto_se_pago_con_cada_medio()
    {
        // En "Ventas del turno", la parte en efectivo de una venta mixta debe sumar en la tarjeta de Efectivo.
        var producto = await CrearProductoAsync(stock: 10m);
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja,
            [new LineaVentaDto(producto.Id, 3m)],
            [new PagoDto(MetodoPago.Efectivo, 1_000m), new PagoDto(MetodoPago.Nequi, 2_000m, "N-123")],
            3_000m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var venta = (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;

        var delTurno = (await Api.GetFromJsonAsync<List<VentaResumenDto>>($"{Rutas.Ventas}?turnoId={await TurnoActualIdAsync()}"))!;
        var resumen = delTurno.Single(v => v.Id == venta.Id);

        Assert.NotNull(resumen.Pagos);
        Assert.Equal(1_000m, resumen.Pagos.Where(p => p.MetodoPago == MetodoPago.Efectivo).Sum(p => p.Valor));
        Assert.Equal(2_000m, resumen.Pagos.Where(p => p.MetodoPago == MetodoPago.Nequi).Sum(p => p.Valor));
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private async Task<long> TurnoActualIdAsync()
    {
        var actual = await Api.GetFromJsonAsync<TurnoActualDto>($"{Rutas.Turnos}/actual?numeroCaja={ServidorDePrueba.NumeroCaja}");
        return actual!.TurnoDelUsuario!.Id;
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal stock)
    {
        var codigo = "A" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, 1000m, 600m, 19m, stock));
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

    private async Task<VentaDto> AnularAsync(long ventaId, string motivo)
    {
        var respuesta = await Api.PostAsJsonAsync($"{Rutas.Ventas}/{ventaId}/anular", new AnularVentaDto(motivo));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;
    }
}
