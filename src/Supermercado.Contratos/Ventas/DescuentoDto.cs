using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Cómo se escribió el descuento de un producto.
/// IMPORTANTE: no cambie el nombre de uno que ya exista, porque viaja como texto entre la caja y el servidor.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TipoDescuento>))]
public enum TipoDescuento
{
    /// <summary>Un porcentaje del valor de la línea (10 = 10 %).</summary>
    Porcentaje,

    /// <summary>Un valor en pesos que se le quita a la línea.</summary>
    Valor,
}

/// <summary>
/// Descuento que el cajero le da a un producto de la venta: un porcentaje (ej. 10 %) o un valor en pesos
/// (ej. $2.000) sobre el total de esa línea.
/// </summary>
public sealed record DescuentoDto(TipoDescuento Tipo, decimal Valor)
{
    /// <summary>Error para mostrar si el descuento no tiene sentido (null si está bien).</summary>
    public string? Revisar()
    {
        if (!Enum.IsDefined(Tipo))
            return "Tipo de descuento no válido.";

        if (Tipo == TipoDescuento.Porcentaje)
        {
            if (Valor <= 0 || Valor > 100)
                return "El porcentaje de descuento debe ser mayor que 0 y máximo 100.";
            if (decimal.Round(Valor, 2) != Valor)
                return "El porcentaje de descuento puede tener máximo 2 decimales.";
        }
        else
        {
            if (Valor <= 0 || Valor > RegistrarVentaDto.MaximoDinero)
                return "El descuento debe ser mayor que cero.";
            if (decimal.Round(Valor, CalculadoraVenta.DecimalesTotal) != Valor)
                return "El descuento en pesos no puede tener centavos.";
        }

        return null;
    }

    /// <summary>Texto corto para la pantalla y el tiquete: "10 %" o "$2.000".</summary>
    public override string ToString() => Tipo == TipoDescuento.Porcentaje
        ? $"{Valor:0.##} %"
        : Valor.ToString("C0", System.Globalization.CultureInfo.GetCultureInfo("es-CO"));
}
