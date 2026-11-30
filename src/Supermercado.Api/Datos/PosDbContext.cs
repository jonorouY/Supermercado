using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Dominio;

namespace Supermercado.Api.Datos;

/// <summary>Conexión con la base de datos PostgreSQL.</summary>
public class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options)
{
    public DbSet<Producto> Productos => Set<Producto>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Producto>(producto =>
        {
            producto.ToTable("productos");
            producto.Property(p => p.CodigoBarras).HasMaxLength(50).IsRequired();
            producto.Property(p => p.Nombre).HasMaxLength(200).IsRequired();
            producto.Property(p => p.PrecioVenta).HasPrecision(14, 2);
            producto.Property(p => p.Costo).HasPrecision(14, 2);
            producto.Property(p => p.PorcentajeIva).HasPrecision(5, 2);
            producto.Property(p => p.Stock).HasPrecision(14, 3);

            // El código de barras no se puede repetir, y buscar por él debe ser instantáneo.
            producto.HasIndex(p => p.CodigoBarras).IsUnique();
            producto.HasIndex(p => p.Nombre);
        });
    }
}
