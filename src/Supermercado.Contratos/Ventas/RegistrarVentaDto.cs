namespace Supermercado.Contratos.Ventas;

/// <summary>
/// Un producto del carrito: cuál y cuántos (puede tener decimales si es por peso), con su descuento si se le dio.
/// </summary>
public sealed record LineaVentaDto(int ProductoId, decimal Cantidad, DescuentoDto? Descuento = null,
    ProductoComunDto? Comun = null)
{
    public string? RevisarProducto() => Comun is null
        ? ProductoId > 0 ? null : "Indica el producto de la línea."
        : ProductoId != 0 ? "Una línea común no debe indicar un producto del catálogo." : Comun.Revisar(Cantidad);
}

/// <summary>Descripción y precio de una venta sin producto de catálogo ni inventario.</summary>
public sealed record ProductoComunDto(string? Descripcion, decimal Precio, decimal PorcentajeIva)
{
    public const int MaximoDescripcion = 200;
    public const string NombrePorDefecto = "Producto común";

    public string Nombre => string.IsNullOrWhiteSpace(Descripcion) ? NombrePorDefecto : Descripcion.Trim();

    public string? Revisar(decimal cantidad)
    {
        if (Nombre.Length > MaximoDescripcion)
            return $"La descripción puede tener hasta {MaximoDescripcion} caracteres.";
        if (Precio < 1 || Precio > RegistrarVentaDto.MaximoDinero || Precio != decimal.Truncate(Precio))
            return "El precio del producto común debe ser un importe entero en pesos, mayor que cero.";
        if (PorcentajeIva is not (0m or 5m or 19m))
            return "El IVA del producto común debe ser 0 %, 5 % o 19 %.";
        if (cantidad != decimal.Truncate(cantidad))
            return "Las cantidades de producto común deben ser enteras.";
        return null;
    }
}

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
/// <param name="TokenAutorizacion">
/// Sesión del administrador que autorizó productos comunes, descuentos por encima del tope o fiado por encima del cupo.
/// El servidor revisa que sea de verdad de un administrador activo.
/// </param>
public sealed record RegistrarVentaDto(
    Guid IdOperacion,
    int NumeroCaja,
    IReadOnlyList<LineaVentaDto> Lineas,
    IReadOnlyList<PagoDto> Pagos,
    decimal TotalEsperado,
    string? TokenAutorizacion = null,
    int? ClienteId = null)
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
        else if (Lineas.Any(l => l is null))
            errores[nameof(Lineas)] = ["La venta contiene una línea vacía."];
        else if (Lineas.Any(l => l.Cantidad <= 0 || l.Cantidad > MaximaCantidad))
            errores[nameof(Lineas)] = [$"Cada cantidad debe ser mayor que cero y menor que {MaximaCantidad:N0}."];
        else if (Lineas.Any(l => decimal.Round(l.Cantidad, 3) != l.Cantidad))
            errores[nameof(Lineas)] = ["Las cantidades pueden tener máximo 3 decimales."];
        else if (Lineas.Select(l => l.RevisarProducto()).FirstOrDefault(e => e is not null) is { } errorProducto)
            errores[nameof(Lineas)] = [errorProducto];
        else if (Lineas.Select(l => l.Descuento?.Revisar()).FirstOrDefault(e => e is not null) is { } errorDescuento)
            errores[nameof(Lineas)] = [errorDescuento];

        if (TokenAutorizacion?.Length > 200)
            errores[nameof(TokenAutorizacion)] = ["Autorización no válida."];

        if (Pagos is null || Pagos.Count == 0)
            errores[nameof(Pagos)] = ["Falta indicar cómo pagó el cliente."];
        else if (Pagos.Any(p => p is null))
            errores[nameof(Pagos)] = ["La venta contiene un pago vacío."];
        else if (Pagos.Any(p => p.MetodoPago == MetodoPago.Mixto || !Enum.IsDefined(p.MetodoPago)))
            errores[nameof(Pagos)] = ["Medio de pago no válido."];
        else if (Pagos.GroupBy(p => p.MetodoPago).Any(g => g.Count() > 1))
            errores[nameof(Pagos)] = ["Cada medio de pago puede ir una sola vez."];
        else if (Pagos.Any(p => p.Valor <= 0 || p.Valor > MaximoDinero))
            errores[nameof(Pagos)] = [$"Cada pago debe ser mayor que cero y menor que {MaximoDinero:N0}."];
        else if (Pagos.Any(p => p.Referencia?.Trim().Length > PagoDto.MaximoReferencia))
            errores[nameof(Pagos)] = [$"La referencia del pago puede tener máximo {PagoDto.MaximoReferencia} caracteres."];
        else if (Pagos.Any(p => p.MetodoPago == MetodoPago.Credito) && ClienteId is null)
            errores[nameof(Pagos)] = ["Para fiar hay que escoger el cliente que queda debiendo (Ctrl+L)."];

        return errores;
    }
}
