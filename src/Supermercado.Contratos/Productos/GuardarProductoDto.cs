namespace Supermercado.Contratos.Productos;

/// <summary>Datos que se envían para crear o modificar un producto.</summary>
/// <param name="Stock">
/// Al crear: inventario inicial. Al modificar: lo que quedó escrito en el formulario; el servidor solo
/// aplica la diferencia frente a <paramref name="StockAnterior"/> (así no se pierden las ventas que se
/// hicieron mientras el formulario estaba abierto).
/// </param>
/// <param name="StockAnterior">
/// Al modificar: el inventario que mostraba el formulario al abrirse. Si es null, el inventario no se toca.
/// </param>
/// <param name="Version">
/// Al modificar: la <see cref="ProductoDto.Version"/> que se leyó. Si otra persona guardó el producto
/// mientras tanto, el servidor responde 409 en vez de borrar sus cambios. Null = no revisar.
/// </param>
/// <param name="StockMinimo">
/// Cuando el inventario llega a este número, el producto sale en "stock bajo" (hay que pedir).
/// 0 = no avisar. Null al modificar = dejar el que tenía.
/// </param>
/// <param name="CodigoBalanza">
/// Código del producto en la balanza (PLU), para leer las etiquetas de peso. Null = dejar el que tenía;
/// vacío = quitarlo.
/// </param>
/// <param name="Categoria">
/// Nombre de la categoría. Si no existe, se crea (sin importar mayúsculas: "aseo" usa "Aseo").
/// Null = dejar la que tenía; vacío = sin categoría.
/// </param>
/// <param name="ProveedorId">Null = conservar el proveedor en una edición; 0 = quitar la asignación.</param>
public sealed record GuardarProductoDto(
    string CodigoBarras,
    string Nombre,
    decimal PrecioVenta,
    decimal Costo,
    decimal PorcentajeIva,
    decimal Stock,
    bool Activo = true,
    decimal? StockAnterior = null,
    int? Version = null,
    decimal? StockMinimo = null,
    string? CodigoBalanza = null,
    string? Categoria = null,
    bool? EsGranel = null,
    int? ProveedorId = null)
{
    /// <summary>Precio o costo más alto que se acepta (evita errores de digitación, como un cero de más).</summary>
    public const decimal MaximoPrecio = 100_000_000m;

    /// <summary>Inventario más alto (o más negativo) que se acepta.</summary>
    public const decimal MaximoStock = 9_999_999m;

    /// <summary>Revisa los datos y devuelve los errores encontrados (vacío si todo está bien).</summary>
    /// <param name="precioAnterior">
    /// Al modificar: el precio que el producto tiene guardado. Un producto viejo que ya estaba en $0 se puede
    /// seguir guardando así (reactivar, cambiar el nombre...), aunque no se puede vender hasta que tenga precio.
    /// </param>
    public Dictionary<string, string[]> Validar(decimal? precioAnterior = null)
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

        if (PrecioVenta < 0 || (PrecioVenta == 0 && precioAnterior != 0))
            errores[nameof(PrecioVenta)] = ["El precio de venta debe ser mayor que $0 (un producto en $0 saldría gratis)."];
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

        // El inventario que tenía el producto pudo quedar fuera del rango por ventas (muy negativo), así
        // que aquí solo se evita un valor absurdo que desborde la base de datos.
        if (StockAnterior is decimal anterior && Math.Abs(anterior) > MaximoStock * 10)
            errores[nameof(StockAnterior)] = ["El inventario anterior no es válido."];

        if (StockMinimo is decimal minimo)
        {
            if (minimo < 0)
                errores[nameof(StockMinimo)] = ["El stock mínimo no puede ser negativo (use 0 para no avisar)."];
            else if (minimo > MaximoStock)
                errores[nameof(StockMinimo)] = [$"El stock mínimo no puede pasar de {MaximoStock:N0}."];
            else if (decimal.Round(minimo, 3) != minimo)
                errores[nameof(StockMinimo)] = ["El stock mínimo puede tener máximo 3 decimales."];
        }

        if (PorcentajeIva is < 0 or > 100)
            errores[nameof(PorcentajeIva)] = ["El IVA debe estar entre 0 y 100."];

        if (Productos.CodigoBalanza.Revisar(CodigoBalanza) is { } errorBalanza)
            errores[nameof(CodigoBalanza)] = [errorBalanza];
        else if (EsGranel == false && !string.IsNullOrWhiteSpace(CodigoBalanza))
            errores[nameof(EsGranel)] = ["Marca el producto como granel para asignarle un código de báscula."];

        if (GuardarCategoriaDto.Limpiar(Categoria).Length > GuardarCategoriaDto.MaximoNombre)
            errores[nameof(Categoria)] = [$"El nombre de la categoría puede tener máximo {GuardarCategoriaDto.MaximoNombre} letras."];
        if (ProveedorId < 0)
            errores[nameof(ProveedorId)] = ["Seleccione un proveedor válido."];

        return errores;
    }
}
