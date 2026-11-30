using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Habla con el servidor (la API) por la red. La caja NUNCA se conecta directo a la base de datos:
/// todo pasa por aquí. Así el día de mañana el servidor puede estar en la nube sin cambiar la caja.
/// </summary>
public sealed class ClienteApi : IDisposable
{
    private readonly HttpClient _http;

    public ClienteApi(ConfiguracionCliente configuracion)
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri(configuracion.ServidorUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    public Uri Servidor => _http.BaseAddress!;

    public async Task<bool> ServidorDisponibleAsync(CancellationToken ct = default)
    {
        try
        {
            using var respuesta = await _http.GetAsync(Relativa(Rutas.Salud), ct);
            return respuesta.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    public Task<EstadoLicenciaDto?> ObtenerLicenciaAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<EstadoLicenciaDto>(Relativa(Rutas.Licencia), ct);

    public async Task<IReadOnlyList<ProductoDto>> ListarProductosAsync(string? buscar, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Productos);
        if (!string.IsNullOrWhiteSpace(buscar))
            url += "?buscar=" + Uri.EscapeDataString(buscar.Trim());

        return await _http.GetFromJsonAsync<List<ProductoDto>>(url, ct) ?? [];
    }

    /// <summary>Busca un producto por código de barras. Devuelve null si no existe.</summary>
    public async Task<ProductoDto?> ObtenerPorCodigoAsync(string codigoBarras, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Productos) + "/codigo/" + Uri.EscapeDataString(codigoBarras.Trim());
        using var respuesta = await _http.GetAsync(url, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    public async Task<ProductoDto?> ObtenerProductoAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Productos)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    /// <summary>
    /// Envía la venta al servidor. Si el servidor la rechaza (precio cambió, falta dinero...)
    /// lanza <see cref="ErrorApiException"/> con el mensaje para mostrar al cajero.
    /// </summary>
    public async Task<VentaDto> RegistrarVentaAsync(RegistrarVentaDto venta, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.Ventas), venta, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<VentaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la venta.");
    }

    /// <summary>Si la respuesta es un error, lo convierte en un mensaje entendible.</summary>
    private static async Task AsegurarExitoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        if (respuesta.IsSuccessStatusCode)
            return;

        string mensaje;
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
            else
            {
                if (raiz.TryGetProperty("title", out var titulo)) partes.Add(titulo.GetString() ?? "");
                if (raiz.TryGetProperty("detail", out var detalle)) partes.Add(detalle.GetString() ?? "");
            }
            mensaje = string.Join("\n", partes.Where(p => p.Length > 0));
        }
        catch (JsonException)
        {
            mensaje = "";
        }

        if (mensaje.Length == 0)
            mensaje = $"El servidor respondió con error {(int)respuesta.StatusCode} ({respuesta.ReasonPhrase}).";

        throw new ErrorApiException(respuesta.StatusCode, mensaje);
    }

    // Las rutas empiezan con "/"; se la quitamos para que respeten la dirección base.
    private static string Relativa(string ruta) => ruta.TrimStart('/');

    public void Dispose() => _http.Dispose();
}

/// <summary>El servidor respondió, pero rechazó lo que se le pidió. El mensaje se puede mostrar al cajero.</summary>
public sealed class ErrorApiException(HttpStatusCode estado, string mensaje) : Exception(mensaje)
{
    public HttpStatusCode Estado { get; } = estado;
}
