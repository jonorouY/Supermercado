using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Tests;

public sealed class ClienteMovilTests
{
    [Fact]
    public async Task La_sesion_vencida_en_el_dispositivo_no_se_restaura()
    {
        var almacen = new AlmacenPruebas { Sesion = SesionGuardada(DateTimeOffset.UtcNow.AddHours(-1)) };
        var cliente = new ClienteMovil(almacen);

        Assert.True(await cliente.CargarServidorAsync());
        Assert.Null(cliente.Usuario);
        Assert.Null(almacen.Sesion);
    }

    [Fact]
    public async Task El_cierre_envia_el_token_guardado_y_no_lo_reutiliza_en_la_siguiente_peticion()
    {
        var almacen = new AlmacenPruebas { Sesion = SesionGuardada(DateTimeOffset.UtcNow.AddHours(1)) };
        var cierreEnviado = false;
        using var transporte = new Transporte((peticion, _) =>
        {
            if (peticion.Method == HttpMethod.Delete)
            {
                Assert.Equal("Bearer token-pruebas", peticion.Headers.Authorization?.ToString());
                cierreEnviado = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            Assert.Null(peticion.Headers.Authorization);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<ProductoDto>()) };
        });
        var cliente = new ClienteMovil(almacen, transporte);
        Assert.True(await cliente.CargarServidorAsync());

        await cliente.SalirAsync();

        Assert.True(cierreEnviado);
        Assert.Null(cliente.Usuario);
        Assert.Null(almacen.Sesion);
        Assert.Empty(await cliente.ProductosAsync("", false, 1, 30));
    }

    [Fact]
    public async Task Un_401_al_consultar_se_identifica_como_sesion_vencida()
    {
        var almacen = new AlmacenPruebas { Sesion = SesionGuardada(DateTimeOffset.UtcNow.AddHours(1)) };
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal("Bearer token-pruebas", peticion.Headers.Authorization?.ToString());
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });
        var cliente = new ClienteMovil(almacen, transporte);
        Assert.True(await cliente.CargarServidorAsync());
        Assert.NotNull(cliente.Usuario);

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.ProductosAsync("", false, 1, 30));

        Assert.Equal(HttpStatusCode.Unauthorized, error.Estado);
        Assert.Contains("Ingrese de nuevo", error.Message);
    }

    [Fact]
    public async Task La_perdida_de_red_mantiene_la_sesion_y_deja_reintentar()
    {
        var almacen = new AlmacenPruebas { Sesion = SesionGuardada(DateTimeOffset.UtcNow.AddHours(1)) };
        var disponible = false;
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal("Bearer token-pruebas", peticion.Headers.Authorization?.ToString());
            return disponible
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Array.Empty<ProductoDto>()) }
                : throw new HttpRequestException("WiFi desconectado");
        });
        var cliente = new ClienteMovil(almacen, transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.ProductosAsync("", false, 1, 30));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.Estado);
        Assert.Contains("No hay conexión", error.Message);
        Assert.NotNull(cliente.Usuario);
        Assert.NotNull(almacen.Sesion);

        disponible = true;
        Assert.Empty(await cliente.ProductosAsync("", false, 1, 30));
    }

    [Fact]
    public async Task La_busqueda_envia_el_texto_codificado_el_filtro_y_la_pagina()
    {
        var producto = new ProductoDto(1, "001", "Café & té", 3500.5m, 0m, 0m, 1.5m, true, DateTimeOffset.UtcNow,
            StockMinimo: 2m);
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal(HttpMethod.Get, peticion.Method);
            Assert.Equal("/api/productos?pagina=2&tamano=30&buscar=Caf%C3%A9%20%26%20t%C3%A9&stockBajo=true",
                peticion.RequestUri!.PathAndQuery);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new[] { producto }) };
        });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var resultado = Assert.Single(await cliente.ProductosAsync(" Café & té ", true, 2, 30));

        Assert.Equal(producto, resultado);
        Assert.True(resultado.StockBajo);
    }

    [Fact]
    public async Task La_lectura_busca_el_codigo_exacto_y_conserva_los_ceros()
    {
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal(HttpMethod.Get, peticion.Method);
            Assert.Equal("/api/productos/codigo/000123", peticion.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        Assert.Null(await cliente.ProductoPorCodigoAsync(" 000123 "));
    }

    [Fact]
    public async Task Recibir_envia_una_compra_y_devuelve_las_existencias_actualizadas()
    {
        var producto = new ProductoDto(17, "000123", "Café", 1000m, 500m, 0m, 4.75m, true, DateTimeOffset.UtcNow);
        Task<AjusteStockDto?>? cuerpo = null;
        var intentos = 0;
        using var transporte = new Transporte((peticion, _) =>
        {
            intentos++;
            Assert.Equal(HttpMethod.Post, peticion.Method);
            Assert.Equal("/api/productos/17/ajustes-stock", peticion.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer token-pruebas", peticion.Headers.Authorization?.ToString());
            cuerpo = peticion.Content!.ReadFromJsonAsync<AjusteStockDto>();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(producto) };
        });
        var cliente = new ClienteMovil(new AlmacenPruebas { Sesion = SesionGuardada(DateTimeOffset.UtcNow.AddHours(1)) },
            transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var resultado = await cliente.RecibirMercanciaAsync(17, 2.75m, " Factura 31 ");

        Assert.Equal(producto, resultado);
        Assert.Equal(1, intentos);
        Assert.NotNull(cuerpo);
        Assert.Equal(new AjusteStockDto(2.75m, TipoMovimiento.Compra, "Factura 31"), await cuerpo);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Recibir_conserva_los_errores_de_sesion_y_permisos(HttpStatusCode estado)
    {
        using var transporte = new Transporte((_, _) => new HttpResponseMessage(estado));
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.RecibirMercanciaAsync(17, 1m, null));

        Assert.Equal(estado, error.Estado);
    }

    [Fact]
    public async Task Perder_la_conexion_al_recibir_no_reenvia_el_ajuste()
    {
        var intentos = 0;
        using var transporte = new Transporte((_, _) =>
        {
            intentos++;
            throw new HttpRequestException("Se cortó la conexión después de enviar la compra.");
        });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.RecibirMercanciaAsync(17, 1m, null));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.Estado);
        Assert.Equal(1, intentos);
    }

    [Fact]
    public async Task Una_respuesta_incompleta_no_confirma_una_entrada()
    {
        using var transporte = new Transporte((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{") });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.RecibirMercanciaAsync(17, 1m, null));

        Assert.Equal(HttpStatusCode.BadGateway, error.Estado);
    }

    [Fact]
    public async Task Una_cantidad_invalida_se_rechaza_antes_de_enviar()
    {
        using var transporte = new Transporte((_, _) => throw new InvalidOperationException("No debe haber un envío."));
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        var error = await Assert.ThrowsAsync<ErrorApiException>(() => cliente.RecibirMercanciaAsync(17, 0m, null));

        Assert.Equal(HttpStatusCode.BadRequest, error.Estado);
    }

    [Fact]
    public async Task Editar_envia_la_version_original_y_preserva_estado_stock_y_codigo_balanza()
    {
        var original = new ProductoDto(17, "0017", "Café", 4000m, 2000m, 19m, 6.75m, true,
            DateTimeOffset.UtcNow, Version: 5, StockMinimo: 2m, CodigoBalanza: "17");
        var actualizado = original with { Nombre = "Café molido", Stock = 5.75m, Version = 6 };
        Task<GuardarProductoDto?>? enviado = null;
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal(HttpMethod.Put, peticion.Method);
            Assert.Equal("/api/productos/17", peticion.RequestUri!.AbsolutePath);
            enviado = peticion.Content!.ReadFromJsonAsync<GuardarProductoDto>();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(actualizado) };
        });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());
        var datos = new GuardarProductoDto("0017", "Café molido", 4000m, 2000m, 19m, 8m,
            Activo: false, StockAnterior: 6.75m, Version: 4, StockMinimo: 2m, CodigoBalanza: "99");

        Assert.Equal(actualizado, await cliente.ActualizarProductoAsync(original, datos));

        Assert.NotNull(enviado);
        var cuerpo = await enviado;
        Assert.NotNull(cuerpo);
        Assert.Equal(original.Version, cuerpo.Version);
        Assert.True(cuerpo.Activo);
        Assert.Null(cuerpo.StockAnterior);
        Assert.Null(cuerpo.CodigoBalanza);
        Assert.Equal(2m, cuerpo.StockMinimo);
    }

    [Fact]
    public async Task Crear_producto_envia_post_con_el_codigo_y_devuelve_la_ficha_creada()
    {
        var datos = new GuardarProductoDto("00017", "Café molido", 4000m, 2000m, 0m, 0m, StockMinimo: 2m);
        var creado = new ProductoDto(17, datos.CodigoBarras, datos.Nombre, datos.PrecioVenta, datos.Costo, 0m, 0m,
            true, DateTimeOffset.UtcNow, StockMinimo: 2m);
        Task<GuardarProductoDto?>? enviado = null;
        using var transporte = new Transporte((peticion, _) =>
        {
            Assert.Equal(HttpMethod.Post, peticion.Method);
            Assert.Equal("/api/productos", peticion.RequestUri!.AbsolutePath);
            enviado = peticion.Content!.ReadFromJsonAsync<GuardarProductoDto>();
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create(creado) };
        });
        var cliente = new ClienteMovil(new AlmacenPruebas(), transporte);
        Assert.True(await cliente.CargarServidorAsync());

        Assert.Equal(creado, await cliente.CrearProductoAsync(datos));
        Assert.NotNull(enviado);
        Assert.Equal(datos, await enviado);
    }

    private static string SesionGuardada(DateTimeOffset vence) => JsonSerializer.Serialize(
        new SesionDto("token-pruebas", vence, new UsuarioDto(1, "Usuario", "usuario", Rol.Cajero, true, false)),
        JsonSerializerOptions.Web);

    private sealed class Transporte(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken ct) =>
            Task.FromResult(responder(peticion, ct));
    }

    private sealed class AlmacenPruebas : IAlmacenMovil
    {
        private string? _servidor = "http://servidor-pruebas:5080";
        public string? Sesion { get; set; }

        public string? LeerServidor() => _servidor;
        public void GuardarServidor(string servidor) => _servidor = servidor;
        public void BorrarServidor() => _servidor = null;
        public Task<string?> LeerSesionAsync() => Task.FromResult(Sesion);
        public Task GuardarSesionAsync(string sesion) { Sesion = sesion; return Task.CompletedTask; }
        public void BorrarSesion() => Sesion = null;
    }
}
