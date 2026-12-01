using System.IO;
using System.Text;
using Supermercado.Contratos.Tiquetes;

namespace Supermercado.Escritorio.Impresion;

/// <summary>
/// Convierte las líneas del tiquete en comandos ESC/POS, el "idioma" que entienden casi todas las
/// impresoras térmicas: Epson TM-T20, TM-T88IV, TM-T88V... y las genéricas de 58 y 80 mm.
/// </summary>
public static class EscPos
{
    private const byte Esc = 0x1B;
    private const byte Gs = 0x1D;
    private const byte SaltoLinea = 0x0A;

    // Página de códigos PC850 (Europa occidental): trae á é í ó ú ñ ¿ ¡. En Epson es "ESC t 2".
    private const int PaginaPc850 = 850;
    private const byte NumeroPc850 = 2;

    static EscPos() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static byte[] Tiquete(IEnumerable<LineaTiquete> lineas, ConfiguracionImpresora config, bool abrirCajon)
    {
        using var datos = new MemoryStream();
        Inicio(datos, config);

        // El cajón se abre primero, para que el cajero pueda dar el cambio mientras imprime.
        if (abrirCajon)
            datos.Write(ComandoCajon);

        var texto = Codificacion(config);
        foreach (var linea in lineas)
        {
            datos.Write([Esc, (byte)'a', (byte)linea.Alineacion]);       // 0 izquierda, 1 centro, 2 derecha
            datos.Write([Esc, (byte)'E', linea.Negrita ? (byte)1 : (byte)0]);
            datos.Write([Gs, (byte)'!', linea.Grande ? (byte)0x11 : (byte)0]); // doble alto y ancho
            var contenido = config.QuitarTildes ? DisenoTiquete.SinTildes(linea.Texto) : linea.Texto;
            datos.Write(texto.GetBytes(contenido));
            datos.WriteByte(SaltoLinea);
        }

        // Volver a letra normal, avanzar el papel y cortar.
        datos.Write([Esc, (byte)'a', 0, Esc, (byte)'E', 0, Gs, (byte)'!', 0]);
        datos.Write([Esc, (byte)'d', (byte)Math.Clamp(config.LineasFinales, 0, 20)]);
        if (config.CortarPapel)
            datos.Write([Gs, (byte)'V', 66, 0]); // avanzar hasta la cuchilla y cortar

        return datos.ToArray();
    }

    /// <summary>Solo abrir el cajón monedero.</summary>
    public static byte[] SoloCajon()
    {
        using var datos = new MemoryStream();
        datos.Write([Esc, (byte)'@']);
        datos.Write(ComandoCajon);
        return datos.ToArray();
    }

    // ESC p 0 25 250: pulso por el conector del cajón (pin 2), el estándar de Epson y las genéricas.
    private static ReadOnlySpan<byte> ComandoCajon => [Esc, (byte)'p', 0, 25, 250];

    private static void Inicio(Stream datos, ConfiguracionImpresora config)
    {
        datos.Write([Esc, (byte)'@']); // reiniciar la impresora (borra estilos que hayan quedado)
        if (!config.QuitarTildes)
            datos.Write([Esc, (byte)'t', NumeroPc850]);
    }

    private static Encoding Codificacion(ConfiguracionImpresora config) =>
        config.QuitarTildes
            ? Encoding.GetEncoding("us-ascii", new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback)
            : Encoding.GetEncoding(PaginaPc850, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
}
