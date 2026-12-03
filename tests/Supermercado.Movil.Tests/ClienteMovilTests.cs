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
