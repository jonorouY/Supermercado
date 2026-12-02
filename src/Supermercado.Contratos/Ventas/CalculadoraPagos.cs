namespace Supermercado.Contratos.Ventas;

/// <summary>Resultado de repartir los pagos de una venta.</summary>
/// <param name="Error">Por qué no se puede cobrar así (null si todo bien).</param>
/// <param name="Aplicados">Lo que queda pagado con cada medio. El efectivo ya va sin el cambio.</param>
/// <param name="Recibido">Todo lo que entregó el cliente (sumando todos los medios).</param>
/// <param name="Cambio">Lo que se le devuelve en efectivo.</param>
/// <param name="Metodo">El medio de la venta, o <see cref="MetodoPago.Mixto"/> si usó varios.</param>
public sealed record ResultadoPagos(
    string? Error,
    IReadOnlyList<PagoDto> Aplicados,
    decimal Recibido,
    decimal Cambio,
    MetodoPago Metodo)
{
    public bool EsValido => Error is null;
}

/// <summary>
/// Cuentas de los pagos de una venta. Las usan la caja (para mostrar cuánto falta o el cambio)
/// y el servidor (para guardar), así los dos llegan al mismo resultado.
///
/// Reglas:
///  - Solo el efectivo puede dar cambio. Tarjeta y transferencias no pueden sumar más que el total.
///  - Entre todos los medios deben cubrir el total.
/// </summary>
public static class CalculadoraPagos
{
    /// <summary>Lo que falta por pagar (0 si ya está cubierto).</summary>
    public static decimal Falta(decimal total, IEnumerable<PagoDto> pagos) =>
        Math.Max(0, total - pagos.Sum(p => p.Valor));

    public static ResultadoPagos Calcular(decimal total, IReadOnlyList<PagoDto> pagos)
    {
        var recibido = pagos.Sum(p => p.Valor);
        var efectivo = pagos.Where(p => p.MetodoPago == MetodoPago.Efectivo).Sum(p => p.Valor);
        var otros = recibido - efectivo;

        string? error = null;
        if (otros > total)
            error = $"Tarjeta, transferencias y crédito suman {Pesos(otros)}, más que el total ({Pesos(total)}). Solo el efectivo puede dar cambio.";
        else if (recibido < total)
            error = $"Falta {Pesos(total - recibido)} por pagar.";

        if (error is not null)
            return new ResultadoPagos(error, [], recibido, 0, MetodoPago.Efectivo);

        // Como los otros medios no pasan del total, el cambio siempre sale del efectivo.
        var cambio = recibido - total;
        var aplicados = pagos
            .Select(p => p.MetodoPago == MetodoPago.Efectivo ? p with { Valor = p.Valor - cambio } : p)
            .Where(p => p.Valor > 0)
            .ToList();

        var metodo = aplicados.Count switch
        {
            0 => MetodoPago.Efectivo, // venta de $0
            1 => aplicados[0].MetodoPago,
            _ => MetodoPago.Mixto,
        };
        return new ResultadoPagos(null, aplicados, recibido, cambio, metodo);
    }

    private static string Pesos(decimal valor) =>
        "$" + valor.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-CO"));
}
