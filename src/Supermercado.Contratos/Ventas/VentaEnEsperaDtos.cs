namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Dejar la venta en curso en espera (F1 en la caja), por ejemplo porque al cliente le falta un producto.
/// Se guarda en el servidor: se puede retomar desde cualquier caja y no se pierde si la caja se cierra.
/// Solo se guarda qué productos y cuántos (con su descuento); los precios se vuelven a leer al retomarla.
/// </summary>
/// <param name="Nota">Para reconocerla en la lista, por ejemplo "señora del arroz" (opcional).</param>
/// <param name="ClienteId">El cliente que tenía la venta (Ctrl+L), para recuperarlo con ella. Null si no tenía.</param>
/// <param name="TokenAutorizacion">Sesión del administrador que autoriza los productos comunes, si hace falta.</param>
public sealed record GuardarVentaEnEsperaDto(int NumeroCaja, string? Nota, IReadOnlyList<LineaVentaDto> Lineas,
    int? ClienteId = null, string? TokenAutorizacion = null)
{
    public const int MaximoNota = 100;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (NumeroCaja <= 0)
            errores[nameof(NumeroCaja)] = ["El número de caja debe ser mayor que cero."];

        if (Nota?.Trim().Length > MaximoNota)
            errores[nameof(Nota)] = [$"La nota puede tener máximo {MaximoNota} caracteres."];

        if (TokenAutorizacion?.Length > 200)
            errores[nameof(TokenAutorizacion)] = ["Autorización no válida."];

        if (Lineas is null || Lineas.Count == 0)
            errores[nameof(Lineas)] = ["La venta no tiene productos."];
        else if (Lineas.Count > RegistrarVentaDto.MaximoLineas)
            errores[nameof(Lineas)] = [$"La venta no puede tener más de {RegistrarVentaDto.MaximoLineas} líneas."];
        else if (Lineas.Any(l => l is null))
            errores[nameof(Lineas)] = ["La venta contiene una línea vacía."];
        else if (Lineas.Any(l => l.Cantidad <= 0 || l.Cantidad > RegistrarVentaDto.MaximaCantidad
                                 || decimal.Round(l.Cantidad, 3) != l.Cantidad))
            errores[nameof(Lineas)] = ["Alguna cantidad no es válida."];
        else if (Lineas.Select(l => l.RevisarProducto()).FirstOrDefault(e => e is not null) is { } errorProducto)
            errores[nameof(Lineas)] = [errorProducto];
        else if (Lineas.Select(l => l.Descuento?.Revisar()).FirstOrDefault(e => e is not null) is { } errorDescuento)
            errores[nameof(Lineas)] = [errorDescuento];

        return errores;
    }
}

/// <summary>Una venta en espera, como la muestra la lista de la caja.</summary>
/// <param name="TotalAproximado">Total con los precios de hoy (puede cambiar si un precio cambia antes de retomarla).</param>
public sealed record VentaEnEsperaDto(
    long Id,
    int NumeroCaja,
    string Cajero,
    string? Nota,
    DateTimeOffset CreadaEl,
    decimal TotalAproximado,
    IReadOnlyList<LineaEnEsperaDto> Lineas,
    int? ClienteId = null)
{
    public decimal CantidadArticulos => Lineas.Sum(l => l.Cantidad);
}

/// <summary>Un producto de una venta en espera, con el nombre que tiene hoy (para la lista).</summary>
public sealed record LineaEnEsperaDto(int ProductoId, string Nombre, decimal Cantidad, DescuentoDto? Descuento = null,
    ProductoComunDto? Comun = null);
