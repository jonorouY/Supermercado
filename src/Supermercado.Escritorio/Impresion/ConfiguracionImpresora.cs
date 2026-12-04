using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Supermercado.Contratos.Tiquetes;

namespace Supermercado.Escritorio.Impresion;

/// <summary>Cuándo se imprime el tiquete al cobrar.</summary>
public enum CuandoImprimir
{
    Siempre,
    Preguntar,
    Nunca,
}

/// <summary>
/// La impresora de ESTA caja (cada PC tiene la suya). Se guarda en
/// C:\ProgramData\SupermercadoPOS\impresora.json y se cambia con F10 → Impresora.
/// </summary>
public sealed record ConfiguracionImpresora
{
    /// <summary>Nombre de la impresora en Windows. Vacío: esta caja no imprime.</summary>
    public string? NombreImpresora { get; init; }

    /// <summary>Letras por línea: 32 en papel de 58 mm, 48 en papel de 80 mm.</summary>
    public int Columnas { get; init; } = DisenoTiquete.ColumnasPapel80;

    public bool CortarPapel { get; init; } = true;

    /// <summary>Abrir el cajón monedero (conectado a la impresora) al confirmar un cobro.</summary>
    public bool AbrirCajon { get; init; } = true;

    /// <summary>Para impresoras genéricas que imprimen mal las tildes y la ñ.</summary>
    public bool QuitarTildes { get; init; }

    public CuandoImprimir ImprimirTiquete { get; init; } = CuandoImprimir.Siempre;

    /// <summary>Líneas en blanco al final, para que el tiquete salga completo antes de cortarlo o rasgarlo.</summary>
    public int LineasFinales { get; init; } = 4;

    [JsonIgnore]
    public bool HayImpresora => !string.IsNullOrWhiteSpace(NombreImpresora);

    private static readonly JsonSerializerOptions Opciones = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Ruta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupermercadoPOS", "impresora.json");

    /// <summary>Lee la configuración. Si no existe o está dañada, esta caja queda sin impresora.</summary>
    public static ConfiguracionImpresora Cargar()
    {
        try
        {
            return File.Exists(Ruta)
                ? JsonSerializer.Deserialize<ConfiguracionImpresora>(File.ReadAllText(Ruta), Opciones) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Guardar()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Ruta)!);
        File.WriteAllText(Ruta, JsonSerializer.Serialize(this, Opciones));
    }
}
