using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Proveedores;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Clientes (se ponen en la venta y salen en ella) y proveedores (lista de contactos, solo administrador).</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class ClientesYProveedoresTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task El_cliente_se_guarda_limpio_y_no_se_repite_el_documento()
    {
        var numero = NuevoNumero();
        var conPuntos = string.Join(".", numero.Chunk(3).Select(c => new string(c)));
        var cliente = await CrearClienteAsync(new GuardarClienteDto(TipoDocumento.CedulaCiudadania, conPuntos,
            "  Ana   María  Pérez ", " 300 123 4567 ", " Ana@Correo.COM "));

        Assert.Equal(numero, cliente.NumeroDocumento);
        Assert.Equal("Ana María Pérez", cliente.Nombre);
        Assert.Equal("ana@correo.com", cliente.Correo);
        Assert.Equal($"CC {numero}", cliente.Documento);

        // Mismo documento (escrito sin puntos): rechazado y dice quién lo tiene.
        var repetido = await Api.PostAsJsonAsync(Rutas.Clientes,
            new GuardarClienteDto(TipoDocumento.CedulaCiudadania, numero, "Otra persona"));
        Assert.Equal(HttpStatusCode.BadRequest, repetido.StatusCode);
        Assert.Contains("Ana María Pérez", await repetido.Content.ReadAsStringAsync());

        // El mismo número con otro tipo de documento sí se puede.
        await CrearClienteAsync(new GuardarClienteDto(TipoDocumento.CedulaExtranjeria, numero, "Extranjero"));
    }

    [FactConPostgres]
    public async Task Se_busca_por_nombre_o_documento()
    {
        var numero = NuevoNumero();
        var nombre = "Cliente Buscable " + numero;
        var cliente = await CrearClienteAsync(new GuardarClienteDto(TipoDocumento.Nit, numero + "-7", nombre));

        var porNombre = (await Api.GetFromJsonAsync<List<ClienteDto>>($"{Rutas.Clientes}?buscar=buscable {numero}"))!;
        var porDocumento = (await Api.GetFromJsonAsync<List<ClienteDto>>($"{Rutas.Clientes}?buscar={numero[..5]}"))!;

        Assert.Contains(porNombre, c => c.Id == cliente.Id);
        Assert.Contains(porDocumento, c => c.Id == cliente.Id);
    }

    [FactConPostgres]
    public async Task La_venta_guarda_el_cliente_y_ya_no_se_puede_eliminar()
    {
        var cliente = await CrearClienteAsync(new GuardarClienteDto(TipoDocumento.CedulaCiudadania, NuevoNumero(), "Comprador"));
        var producto = await CrearProductoAsync();

        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja, [new LineaVentaDto(producto.Id, 1m)],
            [new PagoDto(MetodoPago.Efectivo, 1_000m)], 1_000m, ClienteId: cliente.Id));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var venta = (await respuesta.Content.ReadFromJsonAsync<VentaDto>())!;

        Assert.Equal(new ClienteVentaDto(cliente.Id, cliente.TipoDocumento, cliente.NumeroDocumento, cliente.Nombre), venta.Cliente);
        Assert.Equal(cliente.Id, (await Api.GetFromJsonAsync<VentaDto>($"{Rutas.Ventas}/{venta.Id}"))!.Cliente!.Id);

        var eliminar = await Api.DeleteAsync($"{Rutas.Clientes}/{cliente.Id}");
        Assert.Equal(HttpStatusCode.Conflict, eliminar.StatusCode);
    }

    [FactConPostgres]
    public async Task Venta_con_un_cliente_que_no_existe_se_rechaza()
    {
        var producto = await CrearProductoAsync();
        var respuesta = await Api.PostAsJsonAsync(Rutas.Ventas, new RegistrarVentaDto(
            Guid.NewGuid(), ServidorDePrueba.NumeroCaja, [new LineaVentaDto(producto.Id, 1m)],
            [new PagoDto(MetodoPago.Efectivo, 1_000m)], 1_000m, ClienteId: 999_999_999));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Un_cliente_sin_ventas_se_puede_eliminar()
    {
        var cliente = await CrearClienteAsync(new GuardarClienteDto(TipoDocumento.Pasaporte, "AB" + NuevoNumero(), "Turista"));
        Assert.Equal(HttpStatusCode.NoContent, (await Api.DeleteAsync($"{Rutas.Clientes}/{cliente.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.GetAsync($"{Rutas.Clientes}/{cliente.Id}")).StatusCode);
    }

    [FactConPostgres]
    public async Task Proveedores_crear_modificar_buscar_y_eliminar()
    {
        var nombre = "Distribuidora " + NuevoNumero();
        var creado = await (await Api.PostAsJsonAsync(Rutas.Proveedores,
                new GuardarProveedorDto("  " + nombre + " ", "900.111.222-3", "604 555", "Carlos", "Lunes", " ")))
            .Content.ReadFromJsonAsync<ProveedorDto>();
        Assert.Equal(nombre, creado!.Nombre);
        Assert.Null(creado.Notas);

        var modificado = await (await Api.PutAsJsonAsync($"{Rutas.Proveedores}/{creado.Id}",
                new GuardarProveedorDto(nombre, Contacto: "Carlos Gómez", DiasVisita: "Lunes y jueves")))
            .Content.ReadFromJsonAsync<ProveedorDto>();
        Assert.Equal("Lunes y jueves", modificado!.DiasVisita);

        var porVendedor = (await Api.GetFromJsonAsync<List<ProveedorDto>>($"{Rutas.Proveedores}?buscar=carlos gómez"))!;
        Assert.Contains(porVendedor, p => p.Id == creado.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await Api.DeleteAsync($"{Rutas.Proveedores}/{creado.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Api.PostAsJsonAsync(Rutas.Proveedores, new GuardarProveedorDto("  "))).StatusCode);
    }

    [FactConPostgres]
    public async Task Un_cajero_maneja_clientes_pero_no_proveedores()
    {
        var usuario = "caj" + Guid.NewGuid().ToString("N")[..8];
        (await Api.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero", usuario, Rol.Cajero, true, "clave-cajero", DebeCambiarClave: false))).EnsureSuccessStatusCode();
        var cajero = servidor.CrearClienteSinSesion();
        var sesion = await (await cajero.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(usuario, "clave-cajero", 70)))
            .Content.ReadFromJsonAsync<SesionDto>();
        cajero.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion!.Token);

        var cliente = await cajero.PostAsJsonAsync(Rutas.Clientes,
            new GuardarClienteDto(TipoDocumento.CedulaCiudadania, NuevoNumero(), "Creado por cajero"));
        Assert.Equal(HttpStatusCode.Created, cliente.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync(Rutas.Proveedores)).StatusCode);
        var creado = (await cliente.Content.ReadFromJsonAsync<ClienteDto>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.DeleteAsync($"{Rutas.Clientes}/{creado.Id}")).StatusCode);
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private static long _siguiente = 1_000_000_000L + Random.Shared.Next(1_000_000);

    private static string NuevoNumero() => Interlocked.Increment(ref _siguiente).ToString();

    private async Task<ClienteDto> CrearClienteAsync(GuardarClienteDto datos)
    {
        var respuesta = await Api.PostAsJsonAsync(Rutas.Clientes, datos);
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ClienteDto>())!;
    }

    private async Task<ProductoDto> CrearProductoAsync()
    {
        var codigo = "K" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, "Producto " + codigo, 1_000m, 500m, 19m, 50m));
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
