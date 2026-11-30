using System.Security.Cryptography;
using System.Text;

namespace Supermercado.Api.Seguridad;

/// <summary>
/// Convierte una contraseña en una "huella" (hash) que no se puede revertir, usando PBKDF2-SHA256
/// con sal aleatoria. Así, aunque alguien copie la base de datos, no puede ver las contraseñas.
/// Formato guardado: "pbkdf2-sha256$iteraciones$sal$huella" (sal y huella en Base64).
/// </summary>
public static class HashClaves
{
    private const string Prefijo = "pbkdf2-sha256";

    // 100.000 vueltas: tarda unos 50 ms en un i3, lo justo para que adivinar sea muy lento.
    private const int Iteraciones = 100_000;
    private const int BytesSal = 16;
    private const int BytesHuella = 32;

    public static string Crear(string clave)
    {
        var sal = RandomNumberGenerator.GetBytes(BytesSal);
        var huella = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(clave), sal, Iteraciones, HashAlgorithmName.SHA256, BytesHuella);
        return $"{Prefijo}${Iteraciones}${Convert.ToBase64String(sal)}${Convert.ToBase64String(huella)}";
    }

    public static bool Verificar(string clave, string guardado)
    {
        var partes = guardado.Split('$');
        if (partes.Length != 4 || partes[0] != Prefijo || !int.TryParse(partes[1], out var iteraciones) || iteraciones <= 0)
            return false;

        byte[] sal, esperada;
        try
        {
            sal = Convert.FromBase64String(partes[2]);
            esperada = Convert.FromBase64String(partes[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        var calculada = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(clave), sal, iteraciones, HashAlgorithmName.SHA256, esperada.Length);
        return CryptographicOperations.FixedTimeEquals(calculada, esperada);
    }

    /// <summary>
    /// Huella que se usa cuando el usuario no existe, para que la respuesta tarde lo mismo
    /// y no se pueda adivinar qué usuarios existen midiendo el tiempo.
    /// </summary>
    public static readonly string HuellaFalsa = Crear(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
}

/// <summary>Códigos secretos (tokens) de sesión.</summary>
public static class Tokens
{
    /// <summary>Un código aleatorio de 256 bits, imposible de adivinar.</summary>
    public static string Nuevo() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Lo que se guarda en la base de datos: la huella SHA-256 del token, en hexadecimal.</summary>
    public static string Huella(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
