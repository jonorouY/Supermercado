using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Supermercado.Contratos;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Descuentos por producto: el servidor los calcula, el cajero tiene un tope y por encima necesita
/// la sesión de un administrador que lo autorice.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class DescuentosTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;

    [FactConPostgres]
    public async Task El_descuento_se_resta_antes_del_IVA_y_queda_guardado()
    {
        var arroz = await CrearProductoAsync(precio: 1000m);
        var leche = await CrearProductoAsync(precio: 1000m);

        // 3 × $1.000 con 10 % = $2.700; 1 × $1.000 con $250 = $750.
        var venta = await VenderAsync(Admin, ServidorDePrueba.NumeroCaja, 3_450m,
            new LineaVentaDto(arroz.Id, 3m, new DescuentoDto(TipoDescuento.Porcentaje, 10m)),
            new LineaVentaDto(leche.Id, 1m, new DescuentoDto(TipoDescuento.Valor, 250m)));

        Assert.Equal(3_450m, venta.Total);
        Assert.Equal(550m, venta.TotalDescuento);

        var conPorcentaje = venta.Lineas.Single(l => l.ProductoId == arroz.Id);
        Assert.Equal(300m, conPorcentaje.Descuento);
        Assert.Equal(10m, conPorcentaje.PorcentajeDescuento);
        Assert.Equal(2_700m, conPorcentaje.Total);
        Assert.Equal(3_000m, conPorcentaje.TotalSinDescuento);
        Assert.Equal(2_268.91m, conPorcentaje.Base); // 2.700 / 1,19
        Assert.Equal(431.09m, conPorcentaje.Iva);

        var conValor = venta.Lineas.Single(l => l.ProductoId == leche.Id);
        Assert.Equal(250m, conValor.Descuento);
        Assert.Null(conValor.PorcentajeDescuento);
        Assert.Equal(750m, conValor.Total);

        // Se lee igual después (el detalle quedó guardado con el descuento).
        var guardada = await Admin.GetFromJsonAsync<VentaDto>($"{Rutas.Ventas}/{venta.Id}");
        Assert.Equal(550m, guardada!.TotalDescuento);
    }

    [FactConPostgres]
    public async Task Un_descuento_en_pesos_mayor_que_la_linea_se_rechaza()
    {
        var producto = await CrearProductoAsync(precio: 1000m);
        var respuesta = await EnviarVentaAsync(Admin, ServidorDePrueba.NumeroCaja, 0m, null,
            new LineaVentaDto(producto.Id, 1m, new DescuentoDto(TipoDescuento.Valor, 1_500m)));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task El_cajero_necesita_autorizacion_de_un_administrador_si_pasa_del_tope()
    {
        var (cajero, caja) = await CajeroConTurnoAsync();
        var producto = await CrearProductoAsync(precio: 1000m);

        // 10 % es el tope por defecto: lo puede dar solo.
        await VenderAsync(cajero, caja, 900m, new LineaVentaDto(producto.Id, 1m, new DescuentoDto(TipoDescuento.Porcentaje, 10m)));

        // 20 % sin autorización: rechazado.
        var veinte = new LineaVentaDto(producto.Id, 1m, new DescuentoDto(TipoDescuento.Porcentaje, 20m));
        var sinAutorizar = await EnviarVentaAsync(cajero, caja, 800m, null, veinte);
        Assert.Equal(HttpStatusCode.Conflict, sinAutorizar.StatusCode);
        Assert.Equal(Problemas.DescuentoSinAutorizacion, (await sinAutorizar.Content.ReadFromJsonAsync<ProblemDetails>())!.Title);

        // La sesión del propio cajero no sirve para autorizar.
        var conSuSesion = await EnviarVentaAsync(cajero, caja, 800m, cajero.DefaultRequestHeaders.Authorization!.Parameter, veinte);
        Assert.Equal(HttpStatusCode.Conflict, conSuSesion.StatusCode);

        // Con la sesión de un administrador, sí.
        var autorizada = await EnviarVentaAsync(cajero, caja, 800m, Admin.DefaultRequestHeaders.Authorization!.Parameter, veinte);
        Assert.Equal(HttpStatusCode.Created, autorizada.StatusCode);
        Assert.Equal(200m, (await autorizada.Content.ReadFromJsonAsync<VentaDto>())!.TotalDescuento);
    }

    [FactConPostgres]
    public async Task Con_tope_cero_todo_descuento_del_cajero_necesita_autorizacion()
    {
        var original = (await Admin.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio))!;
        var negocio = (string.IsNullOrWhiteSpace(original.Nombre) ? original with { Nombre = "Tienda de pruebas" } : original)
            with { DescuentoMaximoCajero = 0m };
        (await Admin.PutAsJsonAsync(Rutas.Negocio, negocio)).EnsureSuccessStatusCode();
        try
        {
            // El 0 se guarda de verdad (no vuelve al 10 % por defecto).
            Assert.Equal(0m, (await Admin.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio))!.DescuentoMaximoCajero);

            var (cajero, caja) = await CajeroConTurnoAsync();
            var producto = await CrearProductoAsync(precio: 1000m);
            var respuesta = await EnviarVentaAsync(cajero, caja, 950m, null,
                new LineaVentaDto(producto.Id, 1m, new DescuentoDto(TipoDescuento.Valor, 50m)));
            Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);

            // Sin descuento, el cajero vende normal.
            await VenderAsync(cajero, caja, 1000m, new LineaVentaDto(producto.Id, 1m));
        }
        finally
        {
            (await Admin.PutAsJsonAsync(Rutas.Negocio, negocio with { DescuentoMaximoCajero = DatosNegocioDto.DescuentoMaximoPorDefecto }))
                .EnsureSuccessStatusCode();
        }
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private static int _siguienteCaja = 40;

    /// <summary>Un cajero nuevo que ingresó y abrió turno en una caja solo para él.</summary>
    private async Task<(HttpClient Cliente, int Caja)> CajeroConTurnoAsync()
    {
        var caja = Interlocked.Increment(ref _siguienteCaja);
        var usuario = "cajero" + Guid.NewGuid().ToString("N")[..8];
        (await Admin.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero de pruebas", usuario, Rol.Cajero, true, "clave-cajero", DebeCambiarClave: false)))
            .EnsureSuccessStatusCode();

        var cliente = servidor.CrearClienteSinSesion();
        var ingreso = await cliente.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(usuario, "clave-cajero", caja));
        Assert.True(ingreso.IsSuccessStatusCode, await ingreso.Content.ReadAsStringAsync());
        var sesion = (await ingreso.Content.ReadFromJsonAsync<SesionDto>())!;
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);

        (await cliente.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(caja, 0m))).EnsureSuccessStatusCode();
        return (cliente, caja);
    }

    private async Task<ProductoDto> CrearProductoAsync(decimal precio)
    {
        var codigo = "D" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, precio, 600m, 19m, 100m));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private static Task<HttpResponseMessage> EnviarVentaAsync(HttpClient cliente, int caja, decimal total, string? autorizacion,
        params LineaVentaDto[] lineas) =>
        cliente.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), caja, lineas, [new PagoDto(MetodoPago.Efectivo, Math.Max(total, 1m))], total, autorizacion));

    private static async Task<VentaDto> VenderAsync(HttpClient cliente, int caja, decimal total, params LineaVentaDto[] lineas)
    {
        var respuesta = await EnviarVentaAsync(cliente, caja, total, null, lineas);
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;
    }
}
