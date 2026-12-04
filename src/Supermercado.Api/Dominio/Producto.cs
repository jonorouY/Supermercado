namespace Supermercado.Api.Dominio;

/// <summary>Producto que se vende en el supermercado. Se guarda en la tabla "productos".</summary>
public class Producto
{
    public int Id { get; set; }

    /// <summary>Código de barras (EAN-13, etc.) o código interno. No se puede repetir.</summary>
    public string CodigoBarras { get; set; } = "";

    public string Nombre { get; set; } = "";

    /// <summary>Precio al público, con IVA incluido.</summary>
    public decimal PrecioVenta { get; set; }

    /// <summary>Lo que le cuesta el producto al supermercado (para calcular utilidad).</summary>
    public decimal Costo { get; set; }

    /// <summary>Porcentaje de IVA (0, 5, 19...). Servirá también para la facturación electrónica DIAN.</summary>
    public decimal PorcentajeIva { get; set; }

    /// <summary>Cantidad disponible. Es decimal para poder manejar productos por peso (kg).</summary>
    public decimal Stock { get; set; }

    /// <summary>Con este inventario o menos, el producto sale en "stock bajo". 0 = no avisar.</summary>
    public decimal StockMinimo { get; set; }

    /// <summary>
    /// Código del producto en la balanza (PLU), sin ceros a la izquierda. Con él la caja reconoce las etiquetas
    /// de peso que imprime la balanza. Null si el producto no se pesa. No se puede repetir.
    /// </summary>
    public string? CodigoBalanza { get; set; }

    public bool EsGranel { get; set; }

    /// <summary>Categoría del producto (opcional).</summary>
    public int? CategoriaId { get; set; }

    public Categoria? Categoria { get; set; }
    public int? ProveedorId { get; set; }
    public Proveedor? Proveedor { get; set; }

    /// <summary>Los productos no se borran: se desactivan, para no perder el historial de ventas.</summary>
    public bool Activo { get; set; } = true;

    public DateTimeOffset CreadoEl { get; set; }

    public DateTimeOffset ActualizadoEl { get; set; }

    /// <summary>
    /// Sube en 1 cada vez que alguien modifica el producto (no con las ventas). Si dos administradores
    /// editan el mismo producto a la vez, el segundo recibe un aviso en lugar de borrar los cambios del primero.
    /// </summary>
    public int Version { get; set; }
}
