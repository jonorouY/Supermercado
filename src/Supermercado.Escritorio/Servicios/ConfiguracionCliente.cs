using System.IO;
using System.Text.Json;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Configuración de esta caja, leída del archivo config.json que está junto al programa.
///
/// - En el PC principal: "ServidorUrl": "http://localhost:5080"
/// - En una caja secundaria: "ServidorUrl": "http://IP-DEL-PC-PRINCIPAL:5080" (por ejemplo http://192.168.1.10:5080)
/// </summary>
public sealed record ConfiguracionCliente
{
    public const string NombreArchivo = "config.json";

    public string ServidorUrl { get; init; } = "http://localhost:5080";

    public int NumeroCaja { get; init; } = 1;

    public static ConfiguracionCliente Cargar()
    {
        var ruta = Path.Combine(AppContext.BaseDirectory, NombreArchivo);
        if (!File.Exists(ruta))
            return new ConfiguracionCliente();

        var opciones = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };
        return JsonSerializer.Deserialize<ConfiguracionCliente>(File.ReadAllText(ruta), opciones) ?? new ConfiguracionCliente();
    }
}
