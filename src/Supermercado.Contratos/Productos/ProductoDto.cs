namespace Supermercado.Contratos.Productos;

/// <summary>Producto tal como lo envía la API a las cajas y a la futura app de celular.</summary>
public sealed record ProductoDto(
    int Id,
    string CodigoBarras,
    string Nombre,
    decimal PrecioVenta,
    decimal Costo,
    decimal PorcentajeIva,
    decimal Stock,
    bool Activo,
    DateTimeOffset ActualizadoEl,
    int Version = 0,
    decimal StockMinimo = 0,
    string? CodigoBalanza = null,
    int? CategoriaId = null,
    string? Categoria = null,
    bool EsGranel = false,
    int? ProveedorId = null,
    string? Proveedor = null,
    decimal? VentaDiaria = null)
{
    public const int DiasVentaDiaria = 30;

    /// <summary>Hay que pedir: el inventario llegó al mínimo (si el producto tiene mínimo).</summary>
    public bool StockBajo => StockMinimo > 0 && Stock <= StockMinimo;
}

/// <summary>Identificación del proveedor para elegirlo en la ficha de un producto.</summary>
public sealed record ProveedorOpcionDto(int Id, string Nombre);
