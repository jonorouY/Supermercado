using System.IO;
using System.Text.Json;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Los últimos usuarios que ingresaron en esta caja (solo el nombre de usuario, nunca la contraseña),
/// para mostrarlos como botones en la ventana de ingreso. Se guardan en
/// C:\ProgramData\SupermercadoPOS\usuarios-recientes.json, por ejemplo: ["juan","maria"].
/// </summary>
public static class UsuariosRecientes
{
    public const int Maximo = 3;

    private static string Ruta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupermercadoPOS", "usuarios-recientes.json");

    /// <summary>Del más reciente al más viejo. Si el archivo no existe o está dañado, la lista sale vacía.</summary>
    public static IReadOnlyList<string> Leer()
    {
        try
        {
            if (!File.Exists(Ruta))
                return [];
            var nombres = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Ruta)) ?? [];
            return nombres.Where(n => !string.IsNullOrWhiteSpace(n)).Take(Maximo).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    /// <summary>Pone al usuario de primero. Si no se puede guardar, no pasa nada (es solo una ayuda).</summary>
    public static void Recordar(string usuario)
    {
        usuario = usuario.Trim();
        if (usuario.Length == 0)
            return;
        var nombres = Leer().Where(n => !string.Equals(n, usuario, StringComparison.OrdinalIgnoreCase)).Prepend(usuario).Take(Maximo).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Ruta)!);
            File.WriteAllText(Ruta, JsonSerializer.Serialize(nombres));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
