using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Supermercado.Licencias;

/// <summary>
/// Crea y verifica licencias firmadas con criptografía de clave pública (ECDSA P-256).
///
/// - La CLAVE PRIVADA solo la tiene usted (el vendedor del programa). Con ella se emiten licencias.
///   Nunca se sube al repositorio ni se instala donde el cliente.
/// - La CLAVE PÚBLICA va dentro del programa. Solo sirve para comprobar que una licencia
///   es auténtica; con ella no se pueden fabricar licencias nuevas.
/// </summary>
public static class FirmaLicencias
{
    private const int VersionFormato = 1;

    private static readonly JsonSerializerOptions OpcionesJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Genera un par de claves nuevo. Devuelve la privada en formato PEM y la pública en Base64.</summary>
    public static (string ClavePrivadaPem, string ClavePublicaBase64) CrearParDeClaves()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>Firma los datos y devuelve el texto completo del archivo de licencia.</summary>
    public static string Emitir(DatosLicencia datos, string clavePrivadaPem)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(datos, OpcionesJson);

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(clavePrivadaPem);
        var firma = ecdsa.SignData(bytes, HashAlgorithmName.SHA256);

        var archivo = new ArchivoLicencia(VersionFormato, Convert.ToBase64String(bytes), Convert.ToBase64String(firma));
        return JsonSerializer.Serialize(archivo, OpcionesJson);
    }

    /// <summary>Revisa que la licencia sea auténtica y que no esté vencida.</summary>
    /// <param name="textoArchivo">Contenido del archivo licencia.lic.</param>
    /// <param name="clavePublicaBase64">Clave pública que trae el programa.</param>
    /// <param name="hoy">Fecha actual (se recibe como parámetro para poder probarlo).</param>
    public static ResultadoLicencia Verificar(string textoArchivo, string clavePublicaBase64, DateOnly hoy)
    {
        if (string.IsNullOrWhiteSpace(clavePublicaBase64))
            return ResultadoLicencia.Invalida("El programa no tiene configurada una clave pública de licencias.");

        ArchivoLicencia? archivo;
        byte[] contenido, firma;
        try
        {
            archivo = JsonSerializer.Deserialize<ArchivoLicencia>(textoArchivo, OpcionesJson);
            if (archivo is null)
                return ResultadoLicencia.Invalida("El archivo de licencia está vacío.");
            contenido = Convert.FromBase64String(archivo.Contenido);
            firma = Convert.FromBase64String(archivo.Firma);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentNullException)
        {
            return ResultadoLicencia.Invalida("El archivo de licencia está dañado o no tiene el formato correcto.");
        }

        if (archivo.Version != VersionFormato)
            return ResultadoLicencia.Invalida($"Versión de licencia no soportada ({archivo.Version}).");

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(clavePublicaBase64), out _);
            if (!ecdsa.VerifyData(contenido, firma, HashAlgorithmName.SHA256))
                return ResultadoLicencia.Invalida("La licencia no es auténtica (la firma no coincide).");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return ResultadoLicencia.Invalida("La clave pública del programa no es válida.");
        }

        DatosLicencia? datos;
        try
        {
            datos = JsonSerializer.Deserialize<DatosLicencia>(contenido, OpcionesJson);
        }
        catch (JsonException)
        {
            return ResultadoLicencia.Invalida("No se pudo leer el contenido de la licencia.");
        }

        if (datos is null)
            return ResultadoLicencia.Invalida("La licencia no tiene datos.");

        if (datos.VenceEl is { } vence && hoy > vence)
            return new ResultadoLicencia(false, datos, $"La licencia venció el {vence:yyyy-MM-dd}.");

        return new ResultadoLicencia(true, datos, $"Licencia válida para {datos.Cliente} (plan {datos.Plan}).");
    }

    /// <summary>Lee los datos de una licencia sin verificar la firma (solo para mostrarla).</summary>
    public static DatosLicencia? LeerSinVerificar(string textoArchivo)
    {
        var archivo = JsonSerializer.Deserialize<ArchivoLicencia>(textoArchivo, OpcionesJson);
        return archivo is null
            ? null
            : JsonSerializer.Deserialize<DatosLicencia>(Convert.FromBase64String(archivo.Contenido), OpcionesJson);
    }
}
