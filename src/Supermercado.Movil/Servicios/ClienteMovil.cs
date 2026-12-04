using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Movil.Servicios;

/// <summary>
/// Habla con el servidor de Afin POS (el mismo de las cajas). Guarda la dirección del servidor en las preferencias
/// del celular y la sesión en el almacenamiento seguro de Android, para no pedir la contraseña cada vez.
/// </summary>
public sealed class ClienteMovil
{
    public const int PuertoPorDefecto = 5080;

    private readonly IAlmacenMovil _almacen;
    private readonly HttpMessageHandler? _transporte;
    private HttpClient? _http;

    internal ClienteMovil(IAlmacenMovil almacen, HttpMessageHandler? transporte = null)
    {
        _almacen = almacen;
        _transporte = transporte;
    }

    /// <summary>El usuario que ingresó, o null.</summary>
    public UsuarioDto? Usuario { get; private set; }

    public Uri? Servidor => _http?.BaseAddress;

    /// <summary>Carga el servidor guardado (devuelve false si no hay) y, si sigue vigente, la sesión.</summary>
    public async Task<bool> CargarServidorAsync()
    {
        if (!Uri.TryCreate(_almacen.LeerServidor(), UriKind.Absolute, out var uri))
            return false;
        UsarServidor(uri);

        try
        {
            var guardada = await _almacen.LeerSesionAsync();
            var sesion = guardada is null ? null : JsonSerializer.Deserialize<SesionDto>(guardada, JsonSerializerOptions.Web);
            if (sesion is { Usuario: not null } && !string.IsNullOrWhiteSpace(sesion.Token) && sesion.ExpiraEl > DateTimeOffset.UtcNow)
                PonerSesion(sesion);
            else if (guardada is not null)
                _almacen.BorrarSesion();
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or System.Security.SecurityException)
        {
            // El almacenamiento seguro se puede dañar (por ejemplo, al restaurar el celular): se vuelve a ingresar.
            _almacen.BorrarSesion();
        }
        return true;
    }

    /// <summary>
    /// Convierte lo que escribe la persona ("192.168.1.10", "192.168.1.10:5080" o "http://...") en una dirección.
    /// Sin puerto, usa el 5080 del servidor de Afin POS.
    /// </summary>
    public static Uri? LeerDireccion(string texto)
    {
        texto = texto.Trim().TrimEnd('/');
        if (texto.Length == 0 || texto.Contains(' ', StringComparison.Ordinal))
            return null;
        if (!texto.Contains("://", StringComparison.Ordinal))
            texto = "http://" + texto;
        if (!Uri.TryCreate(texto, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.Host.Length == 0)
            return null;
        // "192.168.1.10" o "http://192.168.1.10" (sin ":puerto" escrito): el puerto del servidor de Afin POS.
        var hostYPuerto = texto[(texto.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/')[0];
        if (!hostYPuerto.Contains(':', StringComparison.Ordinal))
            uri = new UriBuilder(uri) { Port = PuertoPorDefecto }.Uri;
        return uri;
    }

    /// <summary>Prueba que en esa dirección responda un servidor de Afin POS y, si responde, la guarda.</summary>
    public async Task ConectarAsync(Uri servidor, CancellationToken ct = default)
    {
        using var prueba = CrearHttp(servidor, TimeSpan.FromSeconds(6));
        HttpStatusCode estado;
        try
        {
            using var respuesta = await prueba.GetAsync(Relativa(Rutas.Salud), ct);
            estado = respuesta.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ErrorApiException(HttpStatusCode.ServiceUnavailable,
                $"No se encontró el servidor en {servidor.Authority}.\n\n" +
                "Revise que el celular esté conectado al WiFi del negocio, que el PC principal esté prendido " +
                "y que la IP sea la correcta.");
        }
        if (estado != HttpStatusCode.OK)
            throw new ErrorApiException(estado, "En esa dirección respondió algo, pero no es el servidor de Afin POS. Revise la IP.");

        _almacen.GuardarServidor(servidor.ToString());
        UsarServidor(servidor);
    }

    public async Task<UsuarioDto> IngresarAsync(string usuario, string clave, CancellationToken ct = default)
    {
        var http = Http;
        http.DefaultRequestHeaders.Authorization = null;
        // NumeroCaja 0: no es una caja (el servidor no lo cuenta como caja conectada).
        using var respuesta = await EnviarAsync(() => http.PostAsJsonAsync(Relativa(Rutas.Sesion),
            new IniciarSesionDto(usuario.Trim(), clave, 0), ct));
        await AsegurarExitoAsync(respuesta, ct);
        var sesion = await respuesta.Content.ReadFromJsonAsync<SesionDto>(ct);
        if (sesion is not { Usuario: not null } || string.IsNullOrWhiteSpace(sesion.Token))
            throw new ErrorApiException(HttpStatusCode.BadGateway, "El servidor no devolvió una sesión válida.");
        PonerSesion(sesion);
        await _almacen.GuardarSesionAsync(JsonSerializer.Serialize(sesion, JsonSerializerOptions.Web));
        return sesion.Usuario;
    }

    /// <summary>Sale de la sesión. Si falla la red no importa: la sesión vence sola.</summary>
    public async Task SalirAsync()
    {
        _almacen.BorrarSesion();
        Usuario = null;
        var http = _http;
        if (http?.DefaultRequestHeaders.Authorization is not { } autorizacion)
            return;
        http.DefaultRequestHeaders.Authorization = null;
        try
        {
            using var corto = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var peticion = new HttpRequestMessage(HttpMethod.Delete, Relativa(Rutas.Sesion));
            peticion.Headers.Authorization = autorizacion;
            using var respuesta = await http.SendAsync(peticion, corto.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>Olvida el servidor (para conectarse a otro).</summary>
    public async Task OlvidarServidorAsync()
    {
        await SalirAsync();
        _almacen.BorrarServidor();
        _http?.Dispose();
        _http = null;
    }

    public async Task<IReadOnlyList<ProductoDto>> ProductosAsync(string buscar, bool stockBajo, int pagina, int tamano,
        CancellationToken ct = default)
    {
        var ruta = FormattableString.Invariant($"{Relativa(Rutas.Productos)}?pagina={pagina}&tamano={tamano}");
        if (!string.IsNullOrWhiteSpace(buscar))
            ruta += $"&buscar={Uri.EscapeDataString(buscar.Trim())}";
        if (stockBajo)
            ruta += "&stockBajo=true";

        using var respuesta = await EnviarAsync(() => Http.GetAsync(ruta, ct));
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<ProductoDto>>(ct) ?? [];
    }

    public async Task<ProductoDto?> ProductoPorCodigoAsync(string codigo, CancellationToken ct = default)
    {
        var ruta = $"{Relativa(Rutas.Productos)}/codigo/{Uri.EscapeDataString(codigo.Trim())}";
        using var respuesta = await EnviarAsync(() => Http.GetAsync(ruta, ct));
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;

        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    public Task<List<CategoriaDto>> CategoriasAsync() => ObtenerAsync<List<CategoriaDto>>(Rutas.Categorias);

    public async Task<bool> CobraIvaAsync() =>
        (await ObtenerAsync<DatosNegocioDto>(Rutas.Negocio)).CobraIva;

    public async Task<ProductoDto> CrearProductoAsync(GuardarProductoDto datos)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            throw new ErrorApiException(HttpStatusCode.BadRequest, string.Join("\n", errores.Values.SelectMany(x => x)));
        using var respuesta = await EnviarAsync(() => Http.PostAsJsonAsync(Relativa(Rutas.Productos), datos));
        await AsegurarExitoAsync(respuesta, CancellationToken.None);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>()
            ?? throw new ErrorApiException(HttpStatusCode.BadGateway, "El servidor no confirmó la creación del producto.");
    }

    public async Task<ProductoDto> ActualizarProductoAsync(ProductoDto original, GuardarProductoDto datos)
    {
        var edicion = datos with
        {
            Activo = original.Activo,
            Version = original.Version,
            Stock = 0m,
            StockAnterior = null,
            CodigoBalanza = null,
        };
        var errores = edicion.Validar(original.PrecioVenta);
        if (errores.Count > 0)
            throw new ErrorApiException(HttpStatusCode.BadRequest, string.Join("\n", errores.Values.SelectMany(x => x)));

        var ruta = FormattableString.Invariant($"{Relativa(Rutas.Productos)}/{original.Id}");
        using var respuesta = await EnviarAsync(() => Http.PutAsJsonAsync(ruta, edicion));
        await AsegurarExitoAsync(respuesta, CancellationToken.None);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>()
            ?? throw new ErrorApiException(HttpStatusCode.BadGateway, "El servidor no confirmó los cambios del producto.");
    }

    private async Task<T> ObtenerAsync<T>(string ruta, CancellationToken ct = default) where T : class
    {
        using var respuesta = await EnviarAsync(() => Http.GetAsync(Relativa(ruta), ct));
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<T>(ct)
            ?? throw new ErrorApiException(HttpStatusCode.BadGateway, "El servidor no devolvió los datos solicitados.");
    }

    public Task<ProductoDto> RecibirMercanciaAsync(int productoId, decimal cantidad, string? nota) =>
        AjustarStockAsync(productoId, new AjusteStockDto(cantidad, TipoMovimiento.Compra, nota?.Trim()));

    public Task<ProductoDto> ProductoAsync(int id) =>
        ObtenerAsync<ProductoDto>(FormattableString.Invariant($"{Rutas.Productos}/{id}"));

    public async Task DesactivarProductoAsync(int id)
    {
        var ruta = FormattableString.Invariant($"{Relativa(Rutas.Productos)}/{id}");
        using var respuesta = await EnviarAsync(() => Http.DeleteAsync(ruta));
        await AsegurarExitoAsync(respuesta, CancellationToken.None);
    }

    public async Task<ProductoDto> AjustarStockAsync(int productoId, AjusteStockDto datos)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            throw new ErrorApiException(HttpStatusCode.BadRequest, string.Join("\n", errores.Values.SelectMany(x => x)));

        var ruta = FormattableString.Invariant($"{Relativa(Rutas.Productos)}/{productoId}/ajustes-stock");
        using var respuesta = await EnviarAsync(() => Http.PostAsJsonAsync(ruta, datos));
        await AsegurarExitoAsync(respuesta, CancellationToken.None);

        // Una respuesta ilegible puede llegar después de que la API haya guardado la entrada.
        try
        {
            if (await respuesta.Content.ReadFromJsonAsync<ProductoDto>() is { } producto && producto.Id == productoId)
                return producto;
        }
        catch (JsonException)
        {
        }

        var operacion = datos.Tipo == TipoMovimiento.Compra ? "la entrada de mercancía" : "el ajuste de inventario";
        throw new ErrorApiException(HttpStatusCode.BadGateway, $"El servidor no confirmó {operacion}.");
    }

    // ───────────────────────────── Reportes ─────────────────────────────

    public Task<TurnoDto> DetalleCierreAsync(long id, CancellationToken ct) =>
        ObtenerAsync<TurnoDto>(FormattableString.Invariant($"{Rutas.Turnos}/{id}"), ct);

    public Task<List<MovimientoCajaDto>> MovimientosCierreAsync(long id, CancellationToken ct) =>
        ObtenerAsync<List<MovimientoCajaDto>>(FormattableString.Invariant($"{Rutas.Turnos}/{id}/movimientos"), ct);

    public Task<List<VentaResumenDto>> VentasDelTurnoAsync(long id, CancellationToken ct) =>
        ObtenerAsync<List<VentaResumenDto>>(FormattableString.Invariant($"{Rutas.Ventas}?turnoId={id}"), ct);

    public async Task<ReporteVentasDto> ReporteVentasAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        using var respuesta = await EnviarAsync(() =>
            Http.GetAsync($"{Relativa(Rutas.Reportes)}/ventas?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}", ct));
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ReporteVentasDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el reporte.");
    }

    public async Task<IReadOnlyList<CierreResumenDto>> CierresAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        using var respuesta = await EnviarAsync(() =>
            Http.GetAsync($"{Relativa(Rutas.Reportes)}/cierres?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}", ct));
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<CierreResumenDto>>(ct) ?? [];
    }

    public async Task<TurnoDto?> TurnoAbiertoDelUsuarioAsync(CancellationToken ct)
    {
        // La sesión móvil no pertenece a una caja. El servidor devuelve el turno propio si existe.
        using var respuesta = await EnviarAsync(() => Http.GetAsync($"{Relativa(Rutas.Turnos)}/actual?numeroCaja=0", ct));
        await AsegurarExitoAsync(respuesta, ct);
        return (await respuesta.Content.ReadFromJsonAsync<TurnoActualDto>(ct))?.TurnoDelUsuario;
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private HttpClient Http => _http ?? throw new InvalidOperationException("Primero conéctese al servidor.");

    private void UsarServidor(Uri servidor)
    {
        _http?.Dispose();
        _http = CrearHttp(new Uri(servidor.ToString().TrimEnd('/') + "/"), TimeSpan.FromSeconds(60));
    }

    private HttpClient CrearHttp(Uri servidor, TimeSpan timeout)
    {
        var cliente = _transporte is null ? new HttpClient() : new HttpClient(_transporte, disposeHandler: false);
        cliente.BaseAddress = servidor;
        cliente.Timeout = timeout;
        return cliente;
    }

    private void PonerSesion(SesionDto sesion)
    {
        Usuario = sesion.Usuario;
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
    }

    /// <summary>Envía la petición y convierte "no hay red" en un mensaje entendible.</summary>
    private async Task<HttpResponseMessage> EnviarAsync(Func<Task<HttpResponseMessage>> enviar)
    {
        try
        {
            return await enviar();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { InnerException: TimeoutException })
        {
            throw new ErrorApiException(HttpStatusCode.ServiceUnavailable,
                $"No hay conexión con el servidor ({Servidor?.Authority}).\n\n" +
                "Revise que el celular esté en el WiFi del negocio y que el PC principal esté prendido.");
        }
    }

    /// <summary>Si el servidor respondió con error, lanza <see cref="ErrorApiException"/> con su mensaje en español.</summary>
    private static async Task AsegurarExitoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        if (respuesta.IsSuccessStatusCode)
            return;

        var mensaje = "";
        try
        {
            using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
            var raiz = json.RootElement;
            var partes = new List<string>();
            if (raiz.TryGetProperty("errors", out var errores) && errores.ValueKind == JsonValueKind.Object)
            {
                foreach (var campo in errores.EnumerateObject())
                    partes.AddRange(campo.Value.EnumerateArray().Select(e => e.GetString() ?? ""));
            }
            else if (raiz.TryGetProperty("detail", out var detalle))
            {
                if (raiz.TryGetProperty("title", out var titulo))
                    partes.Add(titulo.GetString() ?? "");
                partes.Add(detalle.GetString() ?? "");
            }
            mensaje = string.Join("\n", partes.Where(p => p.Length > 0));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
        }

        if (mensaje.Length == 0)
        {
            mensaje = respuesta.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Su sesión se cerró o venció. Ingrese de nuevo.",
                HttpStatusCode.Forbidden => "Su usuario no tiene permiso para ver esto.",
                HttpStatusCode.NotFound => "El servidor no tiene esta función. ¿Está actualizado?",
                _ => $"El servidor respondió con error {(int)respuesta.StatusCode}.",
            };
        }
        throw new ErrorApiException(respuesta.StatusCode, mensaje);
    }

    private static string Relativa(string ruta) => ruta.TrimStart('/');
}

internal interface IAlmacenMovil
{
    string? LeerServidor();
    void GuardarServidor(string servidor);
    void BorrarServidor();
    Task<string?> LeerSesionAsync();
    Task GuardarSesionAsync(string sesion);
    void BorrarSesion();
}

/// <summary>Error que devolvió el servidor (o la red), con un mensaje para mostrar tal cual.</summary>
public sealed class ErrorApiException(HttpStatusCode estado, string mensaje) : Exception(mensaje)
{
    public HttpStatusCode Estado { get; } = estado;
}
