namespace Supermercado.Contratos.Ventas;

/// <summary>Valores de una línea de venta: total con IVA, base sin IVA y el IVA.</summary>
public readonly record struct ValoresLinea(decimal Total, decimal Base, decimal Iva);

/// <summary>
/// Cálculos de dinero de una venta. Lo usan la caja (para mostrar) y el servidor (para guardar),
/// así los dos siempre llegan exactamente al mismo resultado.
///
/// Los precios de los productos YA incluyen el IVA. El IVA se "saca" del precio:
///   base = total / (1 + IVA/100)      iva = total - base
/// </summary>
public static class CalculadoraVenta
{
    /// <summary>
    /// Decimales del total de cada línea. En Colombia no se usan centavos, así que se redondea
    /// a pesos (importa en productos por peso: 0,523 kg × $12.900 = $6.747).
    /// </summary>
    public const int DecimalesTotal = 0;

    /// <summary>Decimales de la base y del IVA (se guardan con centavos, como los pide la DIAN).</summary>
    public const int DecimalesImpuesto = 2;

    /// <summary>
    /// Valores de una línea. El <paramref name="descuento"/> (en pesos, ver <see cref="CalcularDescuento"/>) se
    /// resta del valor de la línea ANTES de sacar el IVA: el impuesto se paga sobre lo que realmente se cobró.
    /// </summary>
    public static ValoresLinea CalcularLinea(decimal precioUnitarioConIva, decimal cantidad, decimal porcentajeIva,
        decimal descuento = 0)
    {
        var total = ValorSinDescuento(precioUnitarioConIva, cantidad) - descuento;
        var baseGravable = porcentajeIva == 0
            ? total
            : Math.Round(total / (1 + porcentajeIva / 100m), DecimalesImpuesto, MidpointRounding.AwayFromZero);
        return new ValoresLinea(total, baseGravable, total - baseGravable);
    }

    /// <summary>Precio × cantidad, redondeado a pesos: lo que vale la línea antes del descuento.</summary>
    public static decimal ValorSinDescuento(decimal precioUnitarioConIva, decimal cantidad) =>
        Math.Round(precioUnitarioConIva * cantidad, DecimalesTotal, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Pesos que se descuentan de una línea que vale <paramref name="valorSinDescuento"/>. Un porcentaje se
    /// redondea a pesos; nunca se descuenta más de lo que vale la línea.
    /// </summary>
    public static decimal CalcularDescuento(decimal valorSinDescuento, DescuentoDto? descuento)
    {
        if (descuento is null || valorSinDescuento <= 0)
            return 0;
        var pesos = descuento.Tipo == TipoDescuento.Porcentaje
            ? Math.Round(valorSinDescuento * descuento.Valor / 100m, DecimalesTotal, MidpointRounding.AwayFromZero)
            : descuento.Valor;
        return Math.Min(pesos, valorSinDescuento);
    }

    /// <summary>Qué porcentaje del valor de la línea representa el descuento (para revisar el tope del cajero).</summary>
    public static decimal PorcentajeDescontado(decimal valorSinDescuento, decimal descuento) =>
        valorSinDescuento <= 0 ? 0 : descuento * 100m / valorSinDescuento;

    /// <summary>Agrupa las líneas por porcentaje de IVA (19 %, 5 %, 0 %), de mayor a menor.</summary>
    public static IReadOnlyList<ResumenIvaDto> DesglosarIva(IEnumerable<(decimal PorcentajeIva, ValoresLinea Valores)> lineas) =>
        lineas
            .GroupBy(l => l.PorcentajeIva)
            .OrderByDescending(g => g.Key)
            .Select(g => new ResumenIvaDto(
                g.Key,
                g.Sum(l => l.Valores.Base),
                g.Sum(l => l.Valores.Iva),
                g.Sum(l => l.Valores.Total)))
            .ToList();

    /// <summary>Cambio que hay que devolver. Negativo si el dinero recibido no alcanza.</summary>
    public static decimal CalcularCambio(decimal total, decimal recibido) => recibido - total;
}
