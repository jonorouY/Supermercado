namespace Supermercado.Contratos.Ventas;

/// <summary>Un producto del carrito: cuál y cuántos (puede tener decimales si es por peso).</summary>
public sealed record LineaVentaDto(int ProductoId, decimal Cantidad);

/// <summary>
/// Lo que la caja envía al servidor al cobrar.
/// El servidor NO confía en los precios de la caja: los vuelve a leer de la base de datos.
/// </summary>
/// <param name="IdOperacion">
/// Número único que la caja inventa para esta venta. Si se cae la red y la caja reenvía la misma
/// venta, el servidor la reconoce y no la guarda dos veces.
/// </param>
/// <param name="TotalEsperado">
/// El total que la caja le mostró al cliente. Si un precio cambió mientras tanto, el servidor
/// rechaza la venta para que el cajero no cobre un valor distinto al que dijo.
/// </param>
/// <param name="Pagos">
/// Cómo pagó el cliente: uno o varios medios (pago mixto). En efectivo va lo que entregó; el servidor
/// calcula el cambio.
/// </param>
public sealed record RegistrarVentaDto(
    Guid IdOperacion,
    int NumeroCaja,
    IReadOnlyList<LineaVentaDto> Lineas,
    IReadOnlyList<PagoDto> Pagos,
    decimal TotalEsperado)
{
    public const int MaximoLineas = 500;
    public const decimal MaximaCantidad = 10_000m;
    public const decimal MaximoDinero = 100_000_000m;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (IdOperacion == Guid.Empty)
            errores[nameof(IdOperacion)] = ["Falta el identificador de la operación."];

        if (NumeroCaja <= 0)
            errores[nameof(NumeroCaja)] = ["El número de caja debe ser mayor que cero."];

        if (Lineas is null || Lineas.Count == 0)
            errores[nameof(Lineas)] = ["La venta no tiene productos."];
        else if (Lineas.Count > MaximoLineas)
            errores[nameof(Lineas)] = [$"La venta no puede tener más de {MaximoLineas} líneas."];
        else if (Lineas.Any(l => l.Cantidad <= 0 || l.Cantidad > MaximaCantidad))
            errores[nameof(Lineas)] = [$"Cada cantidad debe ser mayor que cero y menor que {MaximaCantidad:N0}."];
        else if (Lineas.Any(l => decimal.Round(l.Cantidad, 3) != l.Cantidad))
            errores[nameof(Lineas)] = ["Las cantidades pueden tener máximo 3 decimales."];

        if (Pagos is null || Pagos.Count == 0)
            errores[nameof(Pagos)] = ["Falta indicar cómo pagó el cliente."];
        else if (Pagos.Any(p => p.MetodoPago == MetodoPago.Mixto || !Enum.IsDefined(p.MetodoPago)))
            errores[nameof(Pagos)] = ["Medio de pago no válido."];
        else if (Pagos.GroupBy(p => p.MetodoPago).Any(g => g.Count() > 1))
            errores[nameof(Pagos)] = ["Cada medio de pago puede ir una sola vez."];
        else if (Pagos.Any(p => p.Valor <= 0 || p.Valor > MaximoDinero))
            errores[nameof(Pagos)] = [$"Cada pago debe ser mayor que cero y menor que {MaximoDinero:N0}."];
        else if (Pagos.Any(p => p.Referencia?.Trim().Length > PagoDto.MaximoReferencia))
            errores[nameof(Pagos)] = [$"La referencia del pago puede tener máximo {PagoDto.MaximoReferencia} caracteres."];

        return errores;
    }
}
