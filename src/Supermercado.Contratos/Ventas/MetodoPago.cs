using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Cómo pagó el cliente.
/// IMPORTANTE: no cambie el nombre de uno que ya exista, porque se guarda como texto en la base de datos.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MetodoPago>))]
public enum MetodoPago
{
    Efectivo,
    /// <summary>Tarjeta débito o crédito (datáfono).</summary>
    Tarjeta,
    Nequi,
    Daviplata,
    /// <summary>Transferencia bancaria (Bancolombia, PSE, llaves Bre-B, etc.).</summary>
    Transferencia,
    /// <summary>
    /// Solo para el resumen de una venta pagada con dos o más medios. No se usa como medio de un pago:
    /// el detalle de cada medio queda en los pagos de la venta.
    /// </summary>
    Mixto,
    /// <summary>Fiado: el cliente de la venta queda debiendo este valor (ver el saldo del cliente).</summary>
    Credito,
}

public static class MetodosPago
{
    /// <summary>
    /// Medios con los que se puede pagar, en el orden en que salen en la caja. Daviplata ya no sale (se cobra como
    /// transferencia), pero sigue en el enum por las ventas viejas.
    /// </summary>
    public static readonly IReadOnlyList<MetodoPago> Todos =
        [MetodoPago.Efectivo, MetodoPago.Tarjeta, MetodoPago.Nequi, MetodoPago.Transferencia, MetodoPago.Credito];

    /// <summary>Medios con que un cliente puede abonar a lo que debe (todos menos el crédito).</summary>
    public static readonly IReadOnlyList<MetodoPago> ParaAbonos =
        [MetodoPago.Efectivo, MetodoPago.Tarjeta, MetodoPago.Nequi, MetodoPago.Transferencia];

    /// <summary>Nombre para mostrar al cajero.</summary>
    public static string Nombre(this MetodoPago metodo) => metodo switch
    {
        MetodoPago.Tarjeta => "Tarjeta (débito/crédito)",
        MetodoPago.Transferencia => "Transferencia bancaria",
        MetodoPago.Mixto => "Pago mixto",
        MetodoPago.Credito => "Crédito (fiado)",
        _ => metodo.ToString(),
    };
}
