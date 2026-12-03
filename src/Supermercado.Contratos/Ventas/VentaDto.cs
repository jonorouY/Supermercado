namespace Supermercado.Contratos.Ventas;

/// <summary>Una venta guardada, como la devuelve el servidor.</summary>
/// <param name="Subtotal">Suma de las bases (sin IVA).</param>
/// <param name="MetodoPago">El medio con que se pagó, o Mixto si se usaron varios (el detalle está en Pagos).</param>
/// <param name="Recibido">Todo lo que entregó el cliente, sumando todos los medios.</param>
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
    IReadOnlyList<PagoDto> Pagos,
    IReadOnlyList<DetalleVentaDto> Lineas,
    IReadOnlyList<ResumenIvaDto> DesgloseIva,
    DateTimeOffset? AnuladaEl = null,
    string? MotivoAnulacion = null,
    Clientes.ClienteVentaDto? Cliente = null)
{
    /// <summary>Una venta anulada no cuenta en el cierre de caja y su inventario se devolvió.</summary>
    public bool Anulada => AnuladaEl is not null;

    /// <summary>Pesos descontados en toda la venta (lo que el cliente se ahorró).</summary>
    public decimal TotalDescuento => Lineas.Sum(l => l.Descuento);
}

/// <summary>Anular una venta: el motivo queda guardado (cliente se arrepintió, error al cobrar...).</summary>
public sealed record AnularVentaDto(string Motivo)
{
    public const int MaximoMotivo = 200;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        var motivo = Motivo?.Trim() ?? "";
        if (motivo.Length < 3)
            errores[nameof(Motivo)] = ["Escriba por qué se anula la venta (por ejemplo: el cliente no la llevó)."];
        else if (motivo.Length > MaximoMotivo)
            errores[nameof(Motivo)] = [$"El motivo no puede tener más de {MaximoMotivo} caracteres."];
        return errores;
    }
}

/// <summary>
/// Una línea de la venta, con el nombre y precio que tenía el producto en ese momento.
/// Total, Base e Iva ya tienen restado el descuento.
/// </summary>
/// <param name="Descuento">Pesos descontados en esta línea (0 si no tuvo descuento).</param>
/// <param name="PorcentajeDescuento">El porcentaje que se escribió, si el descuento fue en %; null si fue en pesos.</param>
public sealed record DetalleVentaDto(
    int ProductoId,
    string CodigoBarras,
    string Nombre,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal PorcentajeIva,
    decimal Base,
    decimal Iva,
    decimal Total,
    decimal Descuento = 0,
    decimal? PorcentajeDescuento = null)
{
    /// <summary>Lo que valía la línea antes del descuento (precio × cantidad).</summary>
    public decimal TotalSinDescuento => Total + Descuento;
}

/// <summary>Totales de un porcentaje de IVA (por ejemplo: todo lo que paga 19 %).</summary>
public sealed record ResumenIvaDto(decimal Porcentaje, decimal Base, decimal Iva, decimal Total);

/// <summary>Resumen corto de una venta para listados.</summary>
/// <param name="Pagos">Cuánto se pagó con cada medio (una venta mixta trae varios). Lo usan los totales de "Ventas del turno".</param>
public sealed record VentaResumenDto(long Id, DateTimeOffset FechaHora, int NumeroCaja, decimal Total, MetodoPago MetodoPago,
    int CantidadLineas, bool Anulada = false, IReadOnlyList<PagoDto>? Pagos = null);
