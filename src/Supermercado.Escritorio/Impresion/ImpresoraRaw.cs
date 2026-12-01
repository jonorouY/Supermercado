using System.ComponentModel;
using System.Printing;
using System.Runtime.InteropServices;

namespace Supermercado.Escritorio.Impresion;

/// <summary>
/// Envía bytes tal cual (modo "RAW") a una impresora instalada en Windows. Así los comandos ESC/POS
/// llegan directo a la impresora térmica, con el controlador de Epson o con "Generic / Text Only".
/// </summary>
public static class ImpresoraRaw
{
    /// <summary>Nombres de las impresoras instaladas en este PC (locales y compartidas en red).</summary>
    public static IReadOnlyList<string> Instaladas()
    {
        try
        {
            using var servidor = new LocalPrintServer();
            using var colas = servidor.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);
            return colas.Select(c => c.FullName).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is PrintSystemException or InvalidOperationException or Win32Exception)
        {
            return [];
        }
    }

    /// <summary>Imprime. Si la impresora no existe o está apagada, lanza una excepción con el motivo.</summary>
    public static void Enviar(string impresora, byte[] datos, string documento)
    {
        if (!OpenPrinter(impresora, out var manejador, IntPtr.Zero))
            throw new InvalidOperationException($"No se encontró la impresora «{impresora}». {UltimoError()}");

        try
        {
            var info = new DocInfo { NombreDocumento = documento, TipoDatos = "RAW" };
            if (StartDocPrinter(manejador, 1, info) == 0)
                throw new InvalidOperationException($"La impresora «{impresora}» no aceptó el documento. {UltimoError()}");
            try
            {
                if (!StartPagePrinter(manejador))
                    throw new InvalidOperationException(UltimoError());
                if (!WritePrinter(manejador, datos, datos.Length, out var escritos) || escritos != datos.Length)
                    throw new InvalidOperationException($"No se pudo enviar todo a la impresora. {UltimoError()}");
                EndPagePrinter(manejador);
            }
            finally
            {
                EndDocPrinter(manejador);
            }
        }
        finally
        {
            ClosePrinter(manejador);
        }
    }

    private static string UltimoError() => new Win32Exception(Marshal.GetLastWin32Error()).Message;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class DocInfo
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string NombreDocumento = "";
        [MarshalAs(UnmanagedType.LPWStr)] public string? ArchivoSalida;
        [MarshalAs(UnmanagedType.LPWStr)] public string TipoDatos = "RAW";
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string nombre, out IntPtr manejador, IntPtr predeterminado);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr manejador);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int StartDocPrinter(IntPtr manejador, int nivel, [In] DocInfo info);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr manejador, byte[] datos, int cantidad, out int escritos);
}
