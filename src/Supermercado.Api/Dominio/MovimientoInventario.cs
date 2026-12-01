using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Dominio;

/// <summary>
/// Cada cambio en el inventario de un producto (venta, compra, ajuste). Es el historial que explica
/// por qué el stock tiene el valor que tiene, y la base del futuro módulo de inventario.
/// Se guarda en la tabla "movimientos_inventario".
/// </summary>
public class MovimientoInventario
{
    public long Id { get; set; }

    public int ProductoId { get; set; }

    public TipoMovimiento Tipo { get; set; }

    /// <summary>Cuánto cambió el stock: positivo suma, negativo resta.</summary>
    public decimal Cantidad { get; set; }

    public string? Nota { get; set; }

    /// <summary>La venta que lo produjo (solo para movimientos de tipo Venta).</summary>
    public long? VentaId { get; set; }

    /// <summary>Quién hizo el cambio.</summary>
    public int? UsuarioId { get; set; }

    public DateTimeOffset FechaHora { get; set; }
}
