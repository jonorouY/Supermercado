using System.Net.Http;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Productos;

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

    // Las rutas empiezan con "/"; se la quitamos para que respeten la dirección base.
    private static string Relativa(string ruta) => ruta.TrimStart('/');

    public void Dispose() => _http.Dispose();
}
