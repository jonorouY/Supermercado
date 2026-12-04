using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Supermercado.Api.Licenciamiento;

public sealed record IdentidadEquipo(string? Id)
{
    internal static IdentidadEquipo Detectar() => new(LeerId());

    private static string? LeerId()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        const uint proveedorSmbios = 0x52534D42; // RSMB
        var longitud = GetSystemFirmwareTable(proveedorSmbios, 0, null, 0);
        if (longitud is < 8 or > 1024 * 1024)
            return null;

        var datos = new byte[longitud];
        return GetSystemFirmwareTable(proveedorSmbios, 0, datos, longitud) == longitud
            ? HuellaSmbios(datos)
            : null;
    }

    internal static string? HuellaSmbios(ReadOnlySpan<byte> datos)
    {
        if (datos.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian(datos[4..]) > datos.Length - 8)
            return null;
        var tabla = datos.Slice(8, (int)BinaryPrimitives.ReadUInt32LittleEndian(datos[4..]));
        while (tabla.Length >= 4)
        {
            int longitud = tabla[1];
            if (longitud < 4 || longitud > tabla.Length || tabla[0] == 127)
                break;

            if (tabla[0] == 1 && longitud >= 24)
            {
                var uuid = tabla.Slice(8, 16);
                if (uuid.IndexOfAnyExcept((byte)0) < 0 || uuid.IndexOfAnyExcept((byte)255) < 0)
                    return null;
                return Convert.ToHexStringLower(SHA256.HashData(uuid));
            }

            var finCadenas = tabla[longitud..].IndexOf("\0\0"u8);
            if (finCadenas < 0)
                break;
            tabla = tabla[(longitud + finCadenas + 2)..];
        }
        return null;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetSystemFirmwareTable(uint proveedor, uint tabla, [Out] byte[]? datos, uint capacidad);
}
