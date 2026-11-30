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
}
