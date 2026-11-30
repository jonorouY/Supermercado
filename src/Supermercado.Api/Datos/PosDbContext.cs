using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Dominio;

namespace Supermercado.Api.Datos;

/// <summary>Conexión con la base de datos PostgreSQL.</summary>
public class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options)
{
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Venta> Ventas => Set<Venta>();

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

        modelBuilder.Entity<Venta>(venta =>
        {
            venta.ToTable("ventas");
            venta.Property(v => v.Subtotal).HasPrecision(14, 2);
            venta.Property(v => v.TotalIva).HasPrecision(14, 2);
            venta.Property(v => v.Total).HasPrecision(14, 2);
            venta.Property(v => v.Recibido).HasPrecision(14, 2);
            venta.Property(v => v.Cambio).HasPrecision(14, 2);
            venta.Property(v => v.MetodoPago).HasConversion<string>().HasMaxLength(30);

            // Si la caja reenvía la misma venta (por un corte de red), no se guarda dos veces.
            venta.HasIndex(v => v.IdOperacion).IsUnique();
            // Para reportes por fecha y para el cierre de cada caja.
            venta.HasIndex(v => v.FechaHora);
            venta.HasIndex(v => new { v.NumeroCaja, v.FechaHora });

            venta.HasMany(v => v.Detalles)
                .WithOne()
                .HasForeignKey(d => d.VentaId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VentaDetalle>(detalle =>
        {
            detalle.ToTable("ventas_detalle");
            detalle.Property(d => d.CodigoBarras).HasMaxLength(50).IsRequired();
            detalle.Property(d => d.Nombre).HasMaxLength(200).IsRequired();
            detalle.Property(d => d.Cantidad).HasPrecision(14, 3);
            detalle.Property(d => d.PrecioUnitario).HasPrecision(14, 2);
            detalle.Property(d => d.PorcentajeIva).HasPrecision(5, 2);
            detalle.Property(d => d.Base).HasPrecision(14, 2);
            detalle.Property(d => d.Iva).HasPrecision(14, 2);
            detalle.Property(d => d.Total).HasPrecision(14, 2);

            // Un producto que ya tiene ventas no se puede borrar de la base de datos (solo desactivar).
            detalle.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
