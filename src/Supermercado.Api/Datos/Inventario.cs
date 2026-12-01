using Microsoft.EntityFrameworkCore;

namespace Supermercado.Api.Datos;

/// <summary>Cambios de inventario compartidos por productos y ventas.</summary>
public static class Inventario
{
    /// <summary>
    /// Suma (o resta, si es negativa) la cantidad directamente en la base de datos: "Stock = Stock + cantidad".
    /// Así dos cajas, o una caja y un administrador, nunca se pisan el inventario. No sube la
    /// <see cref="Dominio.Producto.Version"/>: vender no es "modificar el producto".
    /// Devuelve cuántos productos cambió (0 si el producto no existe).
    /// </summary>
    public static Task<int> SumarStockAsync(PosDbContext db, int productoId, decimal cantidad, DateTimeOffset ahora,
        CancellationToken ct) =>
        db.Productos
            .Where(p => p.Id == productoId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Stock, p => p.Stock + cantidad)
                .SetProperty(p => p.ActualizadoEl, ahora), ct);
}
