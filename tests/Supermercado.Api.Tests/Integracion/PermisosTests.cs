using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Permisos de los cajeros: sin el permiso, una tarea de administrador se niega (403); con él, se puede.
/// El cambio de permisos vale de inmediato, sin volver a ingresar.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class PermisosTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;

    [FactConPostgres]
    public async Task Sin_sesion_nadie_puede_conocer_los_usuarios()
    {
        var usuario = "oculto" + Guid.NewGuid().ToString("N")[..8];
        using (var creada = await Admin.PostAsJsonAsync(Rutas.Usuarios,
                   new GuardarUsuarioDto("Nombre privado", usuario, Rol.Cajero, true, "clave-pruebas")))
            creada.EnsureSuccessStatusCode();

        // Saber qué usuarios existen facilita adivinar contraseñas o bloquear cuentas a propósito.
        using var invitado = servidor.CrearClienteSinSesion();
        foreach (var ruta in new[] { $"{Rutas.Sesion}/cuentas", Rutas.Usuarios, Rutas.Sesion })
        {
            using var respuesta = await invitado.GetAsync(ruta);
            Assert.False(respuesta.IsSuccessStatusCode, $"{ruta} respondió {respuesta.StatusCode} sin sesión.");
            Assert.DoesNotContain(usuario, await respuesta.Content.ReadAsStringAsync());
        }
    }

    [FactConPostgres]
    public async Task Un_cajero_con_permiso_de_productos_puede_crearlos()
    {
        var (usuario, cajero) = await CajeroAsync(Permiso.Ninguno);

        var sin = await cajero.PostAsJsonAsync(Rutas.Productos, Producto());
        Assert.Equal(HttpStatusCode.Forbidden, sin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync(Rutas.Proveedores)).StatusCode);

        // El administrador le da el permiso de productos (y nada más).
        var cambio = await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}",
            new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, Rol.Cajero, true, Permisos: Permiso.Productos));
        Assert.True(cambio.IsSuccessStatusCode, await cambio.Content.ReadAsStringAsync());
        Assert.Equal(Permiso.Productos, (await cambio.Content.ReadFromJsonAsync<UsuarioDto>())!.Permisos);

        var con = await cajero.PostAsJsonAsync(Rutas.Productos, Producto());
        Assert.True(con.IsSuccessStatusCode, await con.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync(Rutas.Proveedores)).StatusCode);
    }

    [FactConPostgres]
    public async Task Un_usuario_movil_puede_consultar_productos_y_necesita_sus_permisos_para_reportes_y_ajustes()
    {
        var datos = Producto();
        datos = datos with { Nombre = $"Café {datos.CodigoBarras}", StockMinimo = datos.Stock };
        using var creacion = await Admin.PostAsJsonAsync(Rutas.Productos, datos);
        creacion.EnsureSuccessStatusCode();
        var producto = (await creacion.Content.ReadFromJsonAsync<ProductoDto>())!;

        var (usuario, cliente) = await CajeroAsync(Permiso.Ninguno, numeroCaja: 0);
        using var movil = cliente;
        foreach (var buscar in new[] { $"Cafe {datos.CodigoBarras}", datos.CodigoBarras })
        {
            var ruta = $"{Rutas.Productos}?buscar={Uri.EscapeDataString(buscar)}&stockBajo=true&pagina=1&tamano=30";
            var resultados = await movil.GetFromJsonAsync<List<ProductoDto>>(ruta);
            var resultado = Assert.Single(resultados!);
            Assert.Equal(producto.Id, resultado.Id);
            Assert.Equal(datos.PrecioVenta, resultado.PrecioVenta);
            Assert.Equal(datos.Stock, resultado.Stock);
            Assert.True(resultado.StockBajo);
        }

        var porCodigo = await movil.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/codigo/{producto.CodigoBarras}");
        Assert.Equal(producto.Id, porCodigo!.Id);

        var hoy = DateOnly.FromDateTime(DateTime.Today);
        var rango = $"desde={hoy:yyyy-MM-dd}&hasta={hoy:yyyy-MM-dd}";
        var ventas = $"{Rutas.Reportes}/ventas?{rango}";
        var cierres = $"{Rutas.Reportes}/cierres?{rango}";
        using var ventasSinPermiso = await movil.GetAsync(ventas);
        using var cierresSinPermiso = await movil.GetAsync(cierres);
        Assert.Equal(HttpStatusCode.Forbidden, ventasSinPermiso.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, cierresSinPermiso.StatusCode);

        var rutaAjuste = $"{Rutas.Productos}/{producto.Id}/ajustes-stock";
        var ajuste = new AjusteStockDto(2.75m, TipoMovimiento.Compra, "Factura móvil");
        using var ajusteSinPermiso = await movil.PostAsJsonAsync(rutaAjuste, ajuste);
        Assert.Equal(HttpStatusCode.Forbidden, ajusteSinPermiso.StatusCode);

        using var cambio = await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}",
            new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, Rol.Cajero, true, Permisos: Permiso.Reportes));
        cambio.EnsureSuccessStatusCode();
        using var ventasConPermiso = await movil.GetAsync(ventas);
        using var cierresConPermiso = await movil.GetAsync(cierres);
        Assert.Equal(HttpStatusCode.OK, ventasConPermiso.StatusCode);
        Assert.Equal(HttpStatusCode.OK, cierresConPermiso.StatusCode);

        using var ajusteConReportes = await movil.PostAsJsonAsync(rutaAjuste, ajuste);
        Assert.Equal(HttpStatusCode.Forbidden, ajusteConReportes.StatusCode);
        var posterior = await movil.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}");
        Assert.Equal(producto.Stock, posterior!.Stock);

        using var autorizarRecepcion = await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}",
            new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, Rol.Cajero, true, Permisos: Permiso.Productos));
        autorizarRecepcion.EnsureSuccessStatusCode();
        using var recepcion = await movil.PostAsJsonAsync(rutaAjuste, ajuste);
        recepcion.EnsureSuccessStatusCode();
        var actualizado = (await recepcion.Content.ReadFromJsonAsync<ProductoDto>())!;
        Assert.Equal(producto.Stock + ajuste.Cantidad, actualizado.Stock);
        var historial = await movil.GetFromJsonAsync<List<MovimientoInventarioDto>>($"{Rutas.Productos}/{producto.Id}/movimientos");
        var compra = Assert.Single(historial!, m => m.Tipo == TipoMovimiento.Compra);
        Assert.Equal((ajuste.Cantidad, ajuste.Nota, (int?)usuario.Id), (compra.Cantidad, compra.Nota, compra.UsuarioId));
    }

    [FactConPostgres]
    public async Task Los_permisos_se_guardan_y_se_listan()
    {
        var (usuario, _) = await CajeroAsync(Permiso.Reportes | Permiso.AnularVentas | (Permiso)1024);

        var lista = (await Admin.GetFromJsonAsync<List<UsuarioDto>>(Rutas.Usuarios))!;
        Assert.Equal(Permiso.Reportes | Permiso.AnularVentas, lista.Single(u => u.Id == usuario.Id).Permisos);
    }

    [FactConPostgres]
    public async Task La_base_requiere_permiso_o_autorizacion_y_el_turno_sigue_a_nombre_del_cajero()
    {
        const int numeroCaja = 98;
        var (usuario, cliente) = await CajeroAsync(Permiso.Ninguno, numeroCaja);
        using var cajero = cliente;
        var apertura = new AbrirTurnoDto(numeroCaja, 25_000m);

        foreach (var token in new[] { null, cajero.DefaultRequestHeaders.Authorization!.Parameter })
        {
            using var rechazado = await cajero.PostAsJsonAsync(Rutas.Turnos, apertura with { TokenAutorizacion = token });
            Assert.Equal(HttpStatusCode.Forbidden, rechazado.StatusCode);
        }

        using (var autorizado = await cajero.PostAsJsonAsync(Rutas.Turnos,
                   apertura with { TokenAutorizacion = Admin.DefaultRequestHeaders.Authorization!.Parameter }))
        {
            Assert.Equal(HttpStatusCode.Created, autorizado.StatusCode);
            var turno = (await autorizado.Content.ReadFromJsonAsync<TurnoDto>())!;
            Assert.Equal((usuario.Id, 25_000m), (turno.UsuarioId, turno.BaseInicial));
            using var cerrado = await cajero.PostAsJsonAsync($"{Rutas.Turnos}/{turno.Id}/cerrar", new CerrarTurnoDto(25_000m));
            cerrado.EnsureSuccessStatusCode();
        }

        var datos = new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, Rol.Cajero, true,
            Permisos: Permiso.DefinirBaseInicial);
        (await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}", datos)).EnsureSuccessStatusCode();
        using (var conPermiso = await cajero.PostAsJsonAsync(Rutas.Turnos, apertura))
        {
            Assert.Equal(HttpStatusCode.Created, conPermiso.StatusCode);
            var turno = (await conPermiso.Content.ReadFromJsonAsync<TurnoDto>())!;
            Assert.Equal(25_000m, turno.BaseInicial);
            using var cerrado = await cajero.PostAsJsonAsync($"{Rutas.Turnos}/{turno.Id}/cerrar", new CerrarTurnoDto(25_000m));
            cerrado.EnsureSuccessStatusCode();
        }

        (await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}", datos with { Permisos = Permiso.Ninguno })).EnsureSuccessStatusCode();
        using var sinPermiso = await cajero.PostAsJsonAsync(Rutas.Turnos, apertura);
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);
        using var sinEfectivo = await cajero.PostAsJsonAsync(Rutas.Turnos, apertura with { BaseInicial = 0m });
        Assert.Equal(HttpStatusCode.Created, sinEfectivo.StatusCode);
    }

    [FactConPostgres]
    public async Task Un_cajero_sin_permiso_recibe_403_al_cobrar_o_guardar_un_producto_comun()
    {
        const int numeroCaja = 96;
        var (_, cliente) = await CajeroAsync(Permiso.Ninguno, numeroCaja);
        using var cajero = cliente;
        using var turno = await cajero.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(numeroCaja, 0m));
        turno.EnsureSuccessStatusCode();
        var venta = VentaConComun(numeroCaja);
        var espera = new GuardarVentaEnEsperaDto(numeroCaja, null, venta.Lineas);

        foreach (var token in new[] { null, cajero.DefaultRequestHeaders.Authorization!.Parameter })
        {
            using var cobro = await cajero.PostAsJsonAsync(Rutas.Ventas, venta with { TokenAutorizacion = token });
            using var respaldo = await cajero.PostAsJsonAsync(Rutas.VentasEnEspera, espera with { TokenAutorizacion = token });
            Assert.Equal(HttpStatusCode.Forbidden, cobro.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respaldo.StatusCode);
        }
    }

    [FactConPostgres]
    public async Task Un_cajero_puede_cobrar_y_guardar_un_producto_comun_con_autorizacion()
    {
        const int numeroCaja = 97;
        var (usuario, cliente) = await CajeroAsync(Permiso.Ninguno, numeroCaja);
        using var cajero = cliente;
        using var turno = await cajero.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(numeroCaja, 0m));
        turno.EnsureSuccessStatusCode();
        var venta = VentaConComun(numeroCaja);
        var token = Admin.DefaultRequestHeaders.Authorization!.Parameter;
        var espera = new GuardarVentaEnEsperaDto(numeroCaja, null, venta.Lineas, TokenAutorizacion: token);

        using var respaldo = await cajero.PostAsJsonAsync(Rutas.VentasEnEspera, espera);
        Assert.Equal(HttpStatusCode.Created, respaldo.StatusCode);
        var guardada = (await respaldo.Content.ReadFromJsonAsync<VentaEnEsperaDto>())!;
        Assert.Equal(venta.Lineas[0].Comun, Assert.Single(guardada.Lineas).Comun);
        using var borrado = await cajero.DeleteAsync($"{Rutas.VentasEnEspera}/{guardada.Id}");
        borrado.EnsureSuccessStatusCode();

        using var cobro = await cajero.PostAsJsonAsync(Rutas.Ventas, venta with { TokenAutorizacion = token });
        Assert.Equal(HttpStatusCode.Created, cobro.StatusCode);
        var registrada = (await cobro.Content.ReadFromJsonAsync<VentaDto>())!;
        Assert.Equal(venta.Lineas[0].Comun!.Nombre, Assert.Single(registrada.Lineas).Nombre);

        using var cambio = await Admin.PutAsJsonAsync($"{Rutas.Usuarios}/{usuario.Id}",
            new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, Rol.Cajero, true, Permisos: Permiso.Descuentos));
        cambio.EnsureSuccessStatusCode();
        using var cobroConPermiso = await cajero.PostAsJsonAsync(Rutas.Ventas, venta with { IdOperacion = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Created, cobroConPermiso.StatusCode);

        using var respaldoConPermiso = await cajero.PostAsJsonAsync(Rutas.VentasEnEspera, espera with { TokenAutorizacion = null });
        Assert.Equal(HttpStatusCode.Created, respaldoConPermiso.StatusCode);
        var conPermiso = (await respaldoConPermiso.Content.ReadFromJsonAsync<VentaEnEsperaDto>())!;
        using var borradoConPermiso = await cajero.DeleteAsync($"{Rutas.VentasEnEspera}/{conPermiso.Id}");
        borradoConPermiso.EnsureSuccessStatusCode();
    }

    [FactConPostgres]
    public async Task Con_permiso_de_reportes_se_ven_los_turnos_de_otros()
    {
        var actual = await Admin.GetFromJsonAsync<TurnoActualDto>($"{Rutas.Turnos}/actual?numeroCaja={ServidorDePrueba.NumeroCaja}");
        var turnoAjeno = actual!.TurnoDelUsuario!.Id;

        var (_, sinPermiso) = await CajeroAsync(Permiso.Ninguno);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"{Rutas.Turnos}/{turnoAjeno}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetAsync($"{Rutas.Turnos}/{turnoAjeno}/movimientos")).StatusCode);

        var (_, conReportes) = await CajeroAsync(Permiso.Reportes);
        Assert.Equal(HttpStatusCode.OK, (await conReportes.GetAsync($"{Rutas.Turnos}/{turnoAjeno}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await conReportes.GetAsync($"{Rutas.Turnos}/{turnoAjeno}/movimientos")).StatusCode);
    }

    private static RegistrarVentaDto VentaConComun(int numeroCaja) => new(Guid.NewGuid(), numeroCaja,
        [new(0, 1m, Comun: new ProductoComunDto("Domicilio", 3000m, 0m))],
        [new PagoDto(MetodoPago.Efectivo, 3000m)], 3000m);

    private static GuardarProductoDto Producto()
    {
        var codigo = "77" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);
        return new GuardarProductoDto(codigo, "Permiso " + codigo, 1000m, 600m, 0m, 1m);
    }

    private async Task<(UsuarioDto Usuario, HttpClient Cliente)> CajeroAsync(Permiso permisos, int numeroCaja = 96)
    {
        var nombreUsuario = "permiso" + Guid.NewGuid().ToString("N")[..8];
        var creado = await Admin.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero con permisos", nombreUsuario, Rol.Cajero, true, "clave-cajero", false, permisos));
        Assert.True(creado.IsSuccessStatusCode, await creado.Content.ReadAsStringAsync());
        var usuario = (await creado.Content.ReadFromJsonAsync<UsuarioDto>())!;

        var cliente = servidor.CrearClienteSinSesion();
        var ingreso = await cliente.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(nombreUsuario, "clave-cajero", numeroCaja));
        Assert.True(ingreso.IsSuccessStatusCode, await ingreso.Content.ReadAsStringAsync());
        var sesion = (await ingreso.Content.ReadFromJsonAsync<SesionDto>())!;
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        return (usuario, cliente);
    }
}
