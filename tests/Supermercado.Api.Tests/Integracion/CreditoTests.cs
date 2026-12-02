using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Fiado: cualquier cajero fía dentro del cupo del cliente; pasarlo pide clave de administrador. El saldo es lo fiado
/// (sin ventas anuladas) menos los abonos, y los abonos en efectivo suman a la caja en el cierre.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class CreditoTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;

    [FactConPostgres]
    public async Task El_cajero_fia_dentro_del_cupo_y_pasarlo_pide_un_administrador()
    {
        var (cajero, caja, _) = await CajeroConTurnoAsync();
        var cliente = await CrearClienteAsync(cupo: 3_000m);
        var producto = await CrearProductoAsync(1_000m);

        // 2.000 fiados: dentro del cupo.
        var primera = await VenderAsync(cajero, caja, producto, 2, cliente.Id, null, new PagoDto(MetodoPago.Credito, 2_000m));
        Assert.Equal(HttpStatusCode.Created, primera.StatusCode);
        Assert.Equal(MetodoPago.Credito, (await primera.Content.ReadFromJsonAsync<VentaDto>())!.MetodoPago);

        // 2.000 más: quedaría debiendo 4.000 con cupo de 3.000.
        var sinAutorizar = await VenderAsync(cajero, caja, producto, 2, cliente.Id, null, new PagoDto(MetodoPago.Credito, 2_000m));
        Assert.Equal(HttpStatusCode.Conflict, sinAutorizar.StatusCode);
        Assert.Equal(Problemas.CreditoSinAutorizacion, (await sinAutorizar.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);

        // Mitad en efectivo y mitad fiado: queda en 3.000, justo el cupo.
        var mixta = await VenderAsync(cajero, caja, producto, 2, cliente.Id, null,
            new PagoDto(MetodoPago.Efectivo, 1_000m), new PagoDto(MetodoPago.Credito, 1_000m));
        Assert.Equal(HttpStatusCode.Created, mixta.StatusCode);

        // Con la sesión de un administrador sí pasa del cupo.
        var autorizada = await VenderAsync(cajero, caja, producto, 1, cliente.Id, Admin.DefaultRequestHeaders.Authorization!.Parameter,
            new PagoDto(MetodoPago.Credito, 1_000m));
        Assert.Equal(HttpStatusCode.Created, autorizada.StatusCode);

        var actualizado = (await Admin.GetFromJsonAsync<ClienteDto>($"{Rutas.Clientes}/{cliente.Id}"))!;
        Assert.Equal(4_000m, actualizado.Saldo);
    }

    [FactConPostgres]
    public async Task Fiar_sin_cliente_se_rechaza()
    {
        var producto = await CrearProductoAsync(1_000m);
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(Guid.NewGuid(), ServidorDePrueba.NumeroCaja,
            [new LineaVentaDto(producto.Id, 1m)], [new PagoDto(MetodoPago.Credito, 1_000m)], 1_000m));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Solo_un_administrador_cambia_el_cupo()
    {
        var (cajero, _, _) = await CajeroConTurnoAsync();
        var cliente = await CrearClienteAsync(cupo: 0m);
        var datos = new GuardarClienteDto(cliente.TipoDocumento, cliente.NumeroDocumento, cliente.Nombre, CupoCredito: 50_000m);

        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.PutAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}", datos)).StatusCode);

        // Corregir los demás datos sin tocar el cupo sí puede.
        var sinCupo = datos with { CupoCredito = null, Telefono = "300 000 0000" };
        Assert.Equal(HttpStatusCode.OK, (await cajero.PutAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}", sinCupo)).StatusCode);

        var porAdmin = await Admin.PutAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}", datos);
        Assert.Equal(50_000m, (await porAdmin.Content.ReadFromJsonAsync<ClienteDto>())!.CupoCredito);
    }

    [FactConPostgres]
    public async Task Los_abonos_bajan_el_saldo_y_el_efectivo_suma_en_el_cierre()
    {
        var (cajero, caja, turnoId) = await CajeroConTurnoAsync();
        var cliente = await CrearClienteAsync(cupo: 100_000m);
        var producto = await CrearProductoAsync(10_000m);

        (await VenderAsync(cajero, caja, producto, 3, cliente.Id, null, new PagoDto(MetodoPago.Credito, 30_000m))).EnsureSuccessStatusCode();

        // No puede abonar más de lo que debe.
        var demasiado = await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos",
            new RegistrarAbonoDto(40_000m, MetodoPago.Efectivo, caja));
        Assert.Equal(HttpStatusCode.BadRequest, demasiado.StatusCode);

        // Ni con "crédito".
        var conCredito = await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos",
            new RegistrarAbonoDto(1_000m, MetodoPago.Credito, caja));
        Assert.Equal(HttpStatusCode.BadRequest, conCredito.StatusCode);

        var efectivo = await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos",
            new RegistrarAbonoDto(12_000m, MetodoPago.Efectivo, caja, "Primer pago"));
        Assert.True(efectivo.IsSuccessStatusCode, await efectivo.Content.ReadAsStringAsync());
        (await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos",
            new RegistrarAbonoDto(3_000m, MetodoPago.Nequi, caja))).EnsureSuccessStatusCode();

        var estado = (await cajero.GetFromJsonAsync<EstadoCreditoDto>($"{Rutas.Clientes}/{cliente.Id}/credito"))!;
        Assert.Equal(15_000m, estado.Saldo);
        Assert.Equal(85_000m, estado.Disponible);
        Assert.Equal(3, estado.Movimientos.Count);
        Assert.Equal(2, estado.Movimientos.Count(m => m.EsAbono));

        var deudores = (await cajero.GetFromJsonAsync<List<ClienteDto>>($"{Rutas.Clientes}?conDeuda=true"))!;
        Assert.Contains(deudores, c => c.Id == cliente.Id && c.Saldo == 15_000m);

        // Cierre con base 0: solo el abono en efectivo está en la caja; el fiado y el Nequi no.
        var cierre = await cajero.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/cerrar", new CerrarTurnoDto(12_000m));
        Assert.True(cierre.IsSuccessStatusCode, await cierre.Content.ReadAsStringAsync());
        var turno = (await cierre.Content.ReadFromJsonAsync<TurnoDto>())!;
        Assert.Equal(12_000m, turno.EfectivoEsperado);
        Assert.Equal(0m, turno.Diferencia);
        Assert.Equal(15_000m, turno.TotalAbonos);
        Assert.Equal(12_000m, turno.AbonosEfectivo);
        Assert.Equal(30_000m, turno.TotalFiado);
        Assert.Equal(0m, turno.OtrosMedios);
    }

    [FactConPostgres]
    public async Task Anular_una_venta_fiada_baja_lo_que_debe()
    {
        var cliente = await CrearClienteAsync(cupo: 10_000m);
        var producto = await CrearProductoAsync(5_000m);
        var respuesta = await VenderAsync(Admin, ServidorDePrueba.NumeroCaja, producto, 1, cliente.Id, null,
            new PagoDto(MetodoPago.Credito, 5_000m));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var venta = (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;

        (await Admin.PostAsJsonAsync($"{Rutas.Ventas}/{venta.Id}/anular", new AnularVentaDto("Se equivocó de cliente"))).EnsureSuccessStatusCode();

        var estado = (await Admin.GetFromJsonAsync<EstadoCreditoDto>($"{Rutas.Clientes}/{cliente.Id}/credito"))!;
        Assert.Equal(0m, estado.Saldo);
        Assert.True(Assert.Single(estado.Movimientos).Anulada);
    }

    [FactConPostgres]
    public async Task Una_venta_fiada_que_ya_se_abono_no_se_anula()
    {
        var (cajero, caja, _) = await CajeroConTurnoAsync();
        var cliente = await CrearClienteAsync(cupo: 100_000m);
        var producto = await CrearProductoAsync(10_000m);

        var vendida = await VenderAsync(cajero, caja, producto, 5, cliente.Id, null, new PagoDto(MetodoPago.Credito, 50_000m));
        var venta = (await vendida.Content.ReadFromJsonAsync<VentaDto>())!;
        (await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos",
            new RegistrarAbonoDto(50_000m, MetodoPago.Efectivo, caja))).EnsureSuccessStatusCode();

        // Anularla dejaría al cliente con 50.000 a su favor.
        var anular = await Admin.PostAsJsonAsync($"{Rutas.Ventas}/{venta.Id}/anular", new AnularVentaDto("Se equivocó de cliente"));
        Assert.Equal(HttpStatusCode.Conflict, anular.StatusCode);
        var estado = (await Admin.GetFromJsonAsync<EstadoCreditoDto>($"{Rutas.Clientes}/{cliente.Id}/credito"))!;
        Assert.Equal(0m, estado.Saldo);

        // Sin abonos sí se anula (la deuda desaparece).
        var otra = (await (await VenderAsync(cajero, caja, producto, 1, cliente.Id, null, new PagoDto(MetodoPago.Credito, 10_000m)))
            .Content.ReadFromJsonAsync<VentaDto>())!;
        var anularOtra = await Admin.PostAsJsonAsync($"{Rutas.Ventas}/{otra.Id}/anular", new AnularVentaDto("Prueba"));
        Assert.True(anularOtra.IsSuccessStatusCode, await anularOtra.Content.ReadAsStringAsync());
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private static int _siguienteCaja = 70;
    private static long _siguienteDocumento = 3_000_000_000L + Random.Shared.Next(1_000_000);

    /// <summary>Un cajero nuevo que ingresó y abrió turno (base 0) en una caja solo para él.</summary>
    private async Task<(HttpClient Cliente, int Caja, long TurnoId)> CajeroConTurnoAsync()
    {
        var caja = Interlocked.Increment(ref _siguienteCaja);
        var usuario = "fiador" + Guid.NewGuid().ToString("N")[..8];
        (await Admin.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero de pruebas", usuario, Rol.Cajero, true, "clave-cajero", DebeCambiarClave: false)))
            .EnsureSuccessStatusCode();

        var cliente = servidor.CrearClienteSinSesion();
        var ingreso = await cliente.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(usuario, "clave-cajero", caja));
        Assert.True(ingreso.IsSuccessStatusCode, await ingreso.Content.ReadAsStringAsync());
        var sesion = (await ingreso.Content.ReadFromJsonAsync<SesionDto>())!;
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);

        var turno = await cliente.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(caja, 0m));
        Assert.True(turno.IsSuccessStatusCode, await turno.Content.ReadAsStringAsync());
        return (cliente, caja, (await turno.Content.ReadFromJsonAsync<TurnoDto>())!.Id);
    }

    private async Task<ClienteDto> CrearClienteAsync(decimal cupo)
    {
        var numero = Interlocked.Increment(ref _siguienteDocumento).ToString();
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Clientes,
            new GuardarClienteDto(TipoDocumento.CedulaCiudadania, numero, "Fiado " + numero, CupoCredito: cupo));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ClienteDto>())!;
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio)
    {
        var codigo = "F" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, precio, precio / 2, 19m, 100m));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private static Task<HttpResponseMessage> VenderAsync(HttpClient quien, int caja, ProductoDto producto, int cantidad, int clienteId,
        string? autorizacion, params PagoDto[] pagos) =>
        quien.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(Guid.NewGuid(), caja, [new LineaVentaDto(producto.Id, cantidad)],
            pagos, producto.PrecioVenta * cantidad, autorizacion, ClienteId: clienteId));
}
