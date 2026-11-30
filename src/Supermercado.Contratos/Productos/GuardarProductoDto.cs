namespace Supermercado.Contratos.Productos;

/// <summary>Datos que se envían para crear o modificar un producto.</summary>
public sealed record GuardarProductoDto(
    string CodigoBarras,
    string Nombre,
    decimal PrecioVenta,
    decimal Costo,
    decimal PorcentajeIva,
    decimal Stock,
    bool Activo = true)
{
    /// <summary>Precio o costo más alto que se acepta (evita errores de digitación, como un cero de más).</summary>
    public const decimal MaximoPrecio = 100_000_000m;

    /// <summary>Inventario más alto (o más negativo) que se acepta.</summary>
    public const decimal MaximoStock = 9_999_999m;

    /// <summary>Revisa los datos y devuelve los errores encontrados (vacío si todo está bien).</summary>
    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(CodigoBarras))
            errores[nameof(CodigoBarras)] = ["El código de barras es obligatorio."];
        else if (CodigoBarras.Trim().Length > 50)
            errores[nameof(CodigoBarras)] = ["El código de barras no puede tener más de 50 caracteres."];

        if (string.IsNullOrWhiteSpace(Nombre))
            errores[nameof(Nombre)] = ["El nombre es obligatorio."];
        else if (Nombre.Trim().Length > 200)
            errores[nameof(Nombre)] = ["El nombre no puede tener más de 200 caracteres."];

        if (PrecioVenta < 0)
            errores[nameof(PrecioVenta)] = ["El precio de venta no puede ser negativo."];
        else if (PrecioVenta > MaximoPrecio)
            errores[nameof(PrecioVenta)] = [$"El precio de venta no puede pasar de {MaximoPrecio:N0}."];

        if (Costo < 0)
            errores[nameof(Costo)] = ["El costo no puede ser negativo."];
        else if (Costo > MaximoPrecio)
            errores[nameof(Costo)] = [$"El costo no puede pasar de {MaximoPrecio:N0}."];

        if (Math.Abs(Stock) > MaximoStock)
            errores[nameof(Stock)] = [$"El inventario no puede pasar de {MaximoStock:N0}."];
        else if (decimal.Round(Stock, 3) != Stock)
            errores[nameof(Stock)] = ["El inventario puede tener máximo 3 decimales."];

        if (PorcentajeIva is < 0 or > 100)
            errores[nameof(PorcentajeIva)] = ["El IVA debe estar entre 0 y 100."];

        return errores;
    }
}
