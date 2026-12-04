using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Simula un día completo de un cajero, de abrir a cerrar, y revisa que todo cuadre al peso: el cierre de la
/// caja, el inventario y lo que queda debiendo el cliente. Es la prueba de "simulación" antes de vender.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class DiaCompletoTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;
    private static int _siguienteCaja = 200;

    [FactConPostgres]
    public async Task Un_dia_de_caja_cuadra_al_peso()
    {
        // ── Preparación: dos productos, un cliente con cupo y un cajero con permisos de un día normal.
        var gaseosa = await CrearProductoAsync(precio: 10_000m, iva: 19m, stock: 50m);
        var pan = await CrearProductoAsync(precio: 2_500m, iva: 0m, stock: 20m);
        var cliente = await CrearClienteAsync(cupo: 50_000m);
        var (cajero, caja) = await CajeroAsync(Permiso.Descuentos | Permiso.Fiar | Permiso.AnularVentas
            | Permiso.DineroCaja | Permiso.DefinirBaseInicial);

        // ── Abre con 100.000 de base.
        var abierto = await cajero.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(caja, 100_000m));
        Assert.True(abierto.IsSuccessStatusCode, await abierto.Content.ReadAsStringAsync());
        var turnoId = (await abierto.Content.ReadFromJsonAsync<TurnoDto>())!.Id;

        // ── Ventas del día.
        await VenderAsync(cajero, caja, [new(gaseosa.Id, 2m)], 20_000m, null, new PagoDto(MetodoPago.Efectivo, 20_000m));
        await VenderAsync(cajero, caja, [new(gaseosa.Id, 1m), new(pan.Id, 2m)], 15_000m, null, new PagoDto(MetodoPago.Tarjeta, 15_000m));
        await VenderAsync(cajero, caja, [new(gaseosa.Id, 1m, new DescuentoDto(TipoDescuento.Porcentaje, 10m))], 9_000m, null,
            new PagoDto(MetodoPago.Efectivo, 9_000m));
        // Pago mixto: 5.000 en efectivo y el resto por Nequi.
        await VenderAsync(cajero, caja, [new(pan.Id, 4m)], 10_000m, null,
            new PagoDto(MetodoPago.Efectivo, 5_000m), new PagoDto(MetodoPago.Nequi, 5_000m));
        // Fiado.
        await VenderAsync(cajero, caja, [new(pan.Id, 3m)], 7_500m, cliente.Id, new PagoDto(MetodoPago.Credito, 7_500m));
        // Una venta que se anula (el cliente se arrepintió).
        var anulada = await VenderAsync(cajero, caja, [new(gaseosa.Id, 1m)], 10_000m, null, new PagoDto(MetodoPago.Efectivo, 10_000m));
        var anulacion = await cajero.PostAsJsonAsync($"{Rutas.Ventas}/{anulada.Id}/anular", new AnularVentaDto("Se arrepintió"));
        Assert.True(anulacion.IsSuccessStatusCode, await anulacion.Content.ReadAsStringAsync());

        // ── Dinero que entra y sale de la caja.
        var abono = await cajero.PostAsJsonAsync($"{Rutas.Clientes}/{cliente.Id}/abonos", new RegistrarAbonoDto(5_000m, MetodoPago.Efectivo, caja));
        Assert.True(abono.IsSuccessStatusCode, await abono.Content.ReadAsStringAsync());
        await MovimientoAsync(cajero, turnoId, TipoMovimientoCaja.Retiro, 20_000m, "Caja fuerte");
        await MovimientoAsync(cajero, turnoId, TipoMovimientoCaja.Gasto, 3_000m, "Domicilio");
        await MovimientoAsync(cajero, turnoId, TipoMovimientoCaja.Ingreso, 50_000m, "Sencillo");

        // ── Llega mercancía (la registra el administrador).
        (await Admin.PostAsJsonAsync($"{Rutas.Productos}/{gaseosa.Id}/ajustes-stock",
            new AjusteStockDto(10m, TipoMovimiento.Compra, "Factura 1"))).EnsureSuccessStatusCode();

        // ── Cierre. Efectivo esperado = base 100.000 + ventas en efectivo (20.000 + 9.000 + 5.000)
        //    + abono 5.000 + ingreso 50.000 − retiro 20.000 − gasto 3.000 = 166.000. La anulada no cuenta.
        var cierre = await cajero.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/cerrar", new CerrarTurnoDto(166_000m));
        Assert.True(cierre.IsSuccessStatusCode, await cierre.Content.ReadAsStringAsync());
        var turno = (await cierre.Content.ReadFromJsonAsync<TurnoDto>())!;

        Assert.Equal(166_000m, turno.EfectivoEsperado);
        Assert.Equal(0m, turno.Diferencia);
        Assert.Equal(5, turno.CantidadVentas);
        Assert.Equal(61_500m, turno.TotalVentas);               // 20.000 + 15.000 + 9.000 + 10.000 + 7.500
        Assert.Equal(20_000m, turno.OtrosMedios);               // tarjeta 15.000 + Nequi 5.000
        Assert.Equal(7_500m, turno.TotalFiado);
        Assert.Equal((1, 10_000m), (turno.CantidadAnuladas, turno.TotalAnulado));
        Assert.Equal((50_000m, 20_000m, 3_000m), (turno.TotalIngresos, turno.TotalRetiros, turno.TotalGastos));
        Assert.Equal((5_000m, 5_000m), (turno.TotalAbonos, turno.AbonosEfectivo));
        // IVA: solo la gaseosa lo tiene (19 % incluido): 20.000 + 10.000 + 9.000 vendidos con IVA.
        Assert.Equal(Iva(20_000m) + Iva(10_000m) + Iva(9_000m), turno.TotalIva);

        // ── Inventario: gaseosa 50 − 2 − 1 − 1 − 1 + 1 (anulada) + 10 = 56; pan 20 − 2 − 4 − 3 = 11.
        Assert.Equal(56m, (await Admin.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{gaseosa.Id}"))!.Stock);
        Assert.Equal(11m, (await Admin.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{pan.Id}"))!.Stock);

        // ── El cliente debe lo fiado menos lo que abonó.
        Assert.Equal(2_500m, (await Admin.GetFromJsonAsync<ClienteDto>($"{Rutas.Clientes}/{cliente.Id}"))!.Saldo);
    }

    /// <summary>
    /// Prueba de carga: 5 cajas venden el mismo producto al mismo tiempo. No se pierde ninguna venta ni ninguna
    /// unidad del inventario, y ninguna venta se demora demasiado.
    /// </summary>
    [FactConPostgres]
    public async Task Cinco_cajas_vendiendo_a_la_vez_no_pierden_ventas_ni_inventario()
    {
        const int cajas = 5, ventasPorCaja = 40;
        var producto = await CrearProductoAsync(precio: 1_000m, iva: 19m, stock: 1_000m);
        var cajeros = new List<(HttpClient Cliente, int Caja)>();
        for (var i = 0; i < cajas; i++)
        {
            var cajero = await CajeroAsync(Permiso.Ninguno);
            (await cajero.Cliente.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(cajero.Caja, 0m))).EnsureSuccessStatusCode();
            cajeros.Add(cajero);
        }

        var cronometro = System.Diagnostics.Stopwatch.StartNew();
        var lentas = 0;
        await Task.WhenAll(cajeros.Select(async c =>
        {
            for (var v = 0; v < ventasPorCaja; v++)
            {
                var inicio = cronometro.Elapsed;
                await VenderAsync(c.Cliente, c.Caja, [new(producto.Id, 2m)], 2_000m, null, new PagoDto(MetodoPago.Efectivo, 2_000m));
                if (cronometro.Elapsed - inicio > TimeSpan.FromSeconds(2))
                    Interlocked.Increment(ref lentas);
            }
        }));
        cronometro.Stop();

        // 200 ventas de 2 unidades: el inventario baja exactamente 400.
        var final = (await Admin.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}"))!;
        Assert.Equal(1_000m - cajas * ventasPorCaja * 2m, final.Stock);
        var movimientos = await Admin.GetFromJsonAsync<List<MovimientoInventarioDto>>($"{Rutas.Productos}/{producto.Id}/movimientos?limite=500");
        Assert.Equal(cajas * ventasPorCaja, movimientos!.Count(m => m.Tipo == TipoMovimiento.Venta));
        Assert.Equal(0, lentas);
        Console.WriteLine($"Carga: {cajas * ventasPorCaja} ventas en {cronometro.Elapsed.TotalSeconds:0.0} s " +
                          $"({cronometro.Elapsed.TotalMilliseconds / (cajas * ventasPorCaja):0} ms por venta en promedio con {cajas} cajas a la vez).");
    }

    // IVA incluido en un precio, con centavos (así lo guarda el sistema, como lo pide la DIAN).
    private static decimal Iva(decimal conIva) => conIva - Math.Round(conIva / 1.19m, 2, MidpointRounding.AwayFromZero);

    private static async Task<VentaDto> VenderAsync(HttpClient quien, int caja, LineaVentaDto[] lineas, decimal total, int? clienteId,
        params PagoDto[] pagos)
    {
        var respuesta = await quien.PostAsJsonAsync(Rutas.Ventas,
            new RegistrarVentaDto(Guid.NewGuid(), caja, lineas, pagos, total, ClienteId: clienteId));
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;
    }

    private static async Task MovimientoAsync(HttpClient quien, long turnoId, TipoMovimientoCaja tipo, decimal valor, string concepto)
    {
        var respuesta = await quien.PostAsJsonAsync($"{Rutas.Turnos}/{turnoId}/movimientos", new RegistrarMovimientoCajaDto(tipo, valor, concepto));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio, decimal iva, decimal stock)
    {
        var codigo = "D" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Día " + codigo, precio, precio / 2, iva, stock));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private async Task<ClienteDto> CrearClienteAsync(decimal cupo)
    {
        var numero = Random.Shared.NextInt64(5_000_000_000, 5_999_999_999).ToString();
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Clientes,
            new GuardarClienteDto(TipoDocumento.CedulaCiudadania, numero, "Cliente " + numero, CupoCredito: cupo));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ClienteDto>())!;
    }

    /// <summary>Un cajero nuevo, que ingresó en una caja solo para él (sin turno todavía).</summary>
    private async Task<(HttpClient Cliente, int Caja)> CajeroAsync(Permiso permisos)
    {
        var caja = Interlocked.Increment(ref _siguienteCaja);
        var usuario = "dia" + Guid.NewGuid().ToString("N")[..8];
        var creado = await Admin.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero del día", usuario, Rol.Cajero, true, "clave-cajero", false, permisos));
        Assert.True(creado.IsSuccessStatusCode, await creado.Content.ReadAsStringAsync());

        var cliente = servidor.CrearClienteSinSesion();
        var ingreso = await cliente.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(usuario, "clave-cajero", caja));
        Assert.True(ingreso.IsSuccessStatusCode, await ingreso.Content.ReadAsStringAsync());
        var sesion = (await ingreso.Content.ReadFromJsonAsync<SesionDto>())!;
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        return (cliente, caja);
    }
}
