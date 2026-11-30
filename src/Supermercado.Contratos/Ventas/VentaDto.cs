namespace Supermercado.Contratos.Ventas;

/// <summary>Una venta guardada, como la devuelve el servidor.</summary>
/// <param name="Subtotal">Suma de las bases (sin IVA).</param>
public sealed record VentaDto(
    long Id,
    DateTimeOffset FechaHora,
    int NumeroCaja,
    decimal Subtotal,
    decimal TotalIva,
    decimal Total,
    MetodoPago MetodoPago,
    decimal Recibido,
    decimal Cambio,
    IReadOnlyList<DetalleVentaDto> Lineas,
    IReadOnlyList<ResumenIvaDto> DesgloseIva);

/// <summary>Una línea de la venta, con el nombre y precio que tenía el producto en ese momento.</summary>
public sealed record DetalleVentaDto(
    int ProductoId,
    string CodigoBarras,
    string Nombre,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal PorcentajeIva,
    decimal Base,
    decimal Iva,
    decimal Total);

/// <summary>Totales de un porcentaje de IVA (por ejemplo: todo lo que paga 19 %).</summary>
public sealed record ResumenIvaDto(decimal Porcentaje, decimal Base, decimal Iva, decimal Total);

/// <summary>Resumen corto de una venta para listados.</summary>
public sealed record VentaResumenDto(long Id, DateTimeOffset FechaHora, int NumeroCaja, decimal Total, MetodoPago MetodoPago, int CantidadLineas);
