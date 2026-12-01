namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Un pago dentro de una venta: cuánto se pagó con un medio.
/// Una venta puede tener varios pagos (pago mixto), por ejemplo $20.000 en efectivo y el resto con tarjeta.
/// </summary>
/// <param name="Valor">
/// Al cobrar: lo que el cliente entregó con ese medio (en efectivo puede ser más que el total, y se da cambio).
/// En una venta guardada: lo que quedó pagado con ese medio (el efectivo ya sin el cambio).
/// </param>
/// <param name="Referencia">Número de aprobación del datáfono o de la transferencia (opcional).</param>
public sealed record PagoDto(MetodoPago MetodoPago, decimal Valor, string? Referencia = null)
{
    public const int MaximoReferencia = 50;
}
