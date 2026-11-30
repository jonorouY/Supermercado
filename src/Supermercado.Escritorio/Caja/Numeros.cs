using System.Globalization;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Caja;

/// <summary>Lee números escritos por el cajero.</summary>
public static class Numeros
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>
    /// Lee una cantidad. Acepta coma o punto como decimal ("0,5" o "0.5"), porque una cantidad
    /// nunca lleva separador de miles.
    /// </summary>
    public static bool IntentarLeerCantidad(string? texto, out decimal cantidad)
    {
        var limpio = (texto ?? "").Trim().Replace('.', ',');
        return decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint, Colombia, out cantidad)
            && cantidad > 0
            && cantidad <= RegistrarVentaDto.MaximaCantidad
            && decimal.Round(cantidad, 3) == cantidad;
    }

    /// <summary>Lee un valor en pesos: "50000", "50.000" o "$ 50.000".</summary>
    public static bool IntentarLeerDinero(string? texto, out decimal valor)
    {
        var limpio = (texto ?? "").Replace("$", "").Replace(" ", "").Trim();
        return decimal.TryParse(limpio, NumberStyles.Number, Colombia, out valor) && valor >= 0;
    }

    /// <summary>
    /// Lee el inventario (stock). Igual que una cantidad: coma o punto como decimal y hasta 3 decimales,
    /// pero puede ser cero o negativo (el inventario puede quedar negativo).
    /// </summary>
    public static bool IntentarLeerStock(string? texto, out decimal stock)
    {
        var limpio = (texto ?? "").Trim().Replace('.', ',');
        return decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Colombia, out stock)
            && decimal.Round(stock, 3) == stock;
    }

    /// <summary>
    /// Lee un precio o costo: "2800", "2.800", "$ 2.800" o "2800,50". El punto solo se acepta como
    /// separador de miles (seguido de 3 dígitos), para que "2800.5" no se lea por error como 28.005.
    /// </summary>
    public static bool IntentarLeerPrecio(string? texto, out decimal valor)
    {
        valor = 0;
        var limpio = (texto ?? "").Replace("$", "").Replace(" ", "").Trim();
        var partes = limpio.Split(',')[0].Split('.');
        if (partes.Skip(1).Any(p => p.Length != 3))
            return false;
        return decimal.TryParse(limpio, NumberStyles.Number, Colombia, out valor)
            && valor >= 0
            && decimal.Round(valor, 2) == valor;
    }

    /// <summary>Muestra un precio para editarlo: 2800 → "2.800" (se vuelve a leer con <see cref="IntentarLeerPrecio"/>).</summary>
    public static string MostrarPrecio(decimal valor) => valor.ToString("#,0.##", Colombia);

    /// <summary>
    /// Muestra una cantidad o stock para editarlo: 1000 → "1000", 12,5 → "12,5". Sin separador de miles,
    /// porque al leer una cantidad el punto se toma como decimal.
    /// </summary>
    public static string MostrarCantidad(decimal valor) => valor.ToString("0.###", Colombia);
}
