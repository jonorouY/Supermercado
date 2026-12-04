using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Dominio;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Proveedores;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Datos;

/// <summary>Conexión con la base de datos PostgreSQL.</summary>
public class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options)
{
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Venta> Ventas => Set<Venta>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Sesion> Sesiones => Set<Sesion>();
    public DbSet<TurnoCaja> Turnos => Set<TurnoCaja>();
    public DbSet<MovimientoInventario> MovimientosInventario => Set<MovimientoInventario>();
    public DbSet<DatosNegocio> DatosNegocio => Set<DatosNegocio>();
    public DbSet<MovimientoCaja> MovimientosCaja => Set<MovimientoCaja>();
    public DbSet<VentaEnEspera> VentasEnEspera => Set<VentaEnEspera>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Cliente> Clientes => Set<Cliente>();
    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<AbonoCredito> AbonosCredito => Set<AbonoCredito>();

    /// <summary>
    /// La función sin_tildes de la base (minúsculas y sin tildes), para buscar con <see cref="Busqueda.Patron"/>.
    /// Solo se puede usar dentro de una consulta.
    /// </summary>
    public static string SinTildes(string texto) =>
        throw new NotSupportedException("SinTildes solo se usa dentro de una consulta a la base.");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(PosDbContext).GetMethod(nameof(SinTildes))!).HasName("sin_tildes").HasSchema("public");

        modelBuilder.Entity<MovimientoCaja>(movimiento =>
        {
            movimiento.ToTable("movimientos_caja");
            movimiento.Property(m => m.Tipo).HasConversion<string>().HasMaxLength(30);
            movimiento.Property(m => m.Valor).HasPrecision(14, 2);
            movimiento.Property(m => m.Concepto).HasMaxLength(RegistrarMovimientoCajaDto.MaximoConcepto).IsRequired();
            movimiento.HasIndex(m => m.TurnoId);
            movimiento.HasOne<TurnoCaja>().WithMany().HasForeignKey(m => m.TurnoId).OnDelete(DeleteBehavior.Restrict);
            movimiento.HasOne(m => m.Usuario).WithMany().HasForeignKey(m => m.UsuarioId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VentaEnEspera>(espera =>
        {
            espera.ToTable("ventas_en_espera");
            espera.Property(e => e.Nota).HasMaxLength(GuardarVentaEnEsperaDto.MaximoNota);
            espera.Property(e => e.Lineas).HasColumnType("jsonb").IsRequired();
            espera.HasIndex(e => e.CreadaEl);
            espera.HasOne(e => e.Usuario).WithMany().HasForeignKey(e => e.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            espera.HasOne<Cliente>().WithMany().HasForeignKey(e => e.ClienteId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DatosNegocio>(negocio =>
        {
            negocio.ToTable("datos_negocio");
            negocio.Property(n => n.Id).ValueGeneratedNever();
            negocio.Property(n => n.Nombre).HasMaxLength(DatosNegocioDto.MaximoCorto).IsRequired();
            negocio.Property(n => n.RazonSocial).HasMaxLength(DatosNegocioDto.MaximoCorto);
            negocio.Property(n => n.Nit).HasMaxLength(30);
            negocio.Property(n => n.Direccion).HasMaxLength(DatosNegocioDto.MaximoCorto);
            negocio.Property(n => n.Ciudad).HasMaxLength(DatosNegocioDto.MaximoCorto);
            negocio.Property(n => n.Telefono).HasMaxLength(50);
            negocio.Property(n => n.Encabezado).HasMaxLength(DatosNegocioDto.MaximoLargo);
            negocio.Property(n => n.MensajePie).HasMaxLength(DatosNegocioDto.MaximoLargo);
            // (La migración le pone 10 % a la fila que ya existía; no se usa HasDefaultValue porque EF
            // dejaría de guardar un 0 escrito por el administrador.)
            negocio.Property(n => n.DescuentoMaximoCajero).HasPrecision(5, 2);
            negocio.Property(n => n.BalanzaPrefijo).HasMaxLength(3);
        });

        modelBuilder.Entity<Producto>(producto =>
        {
            producto.ToTable("productos");
            producto.Property(p => p.CodigoBarras).HasMaxLength(50).IsRequired();
            producto.Property(p => p.Nombre).HasMaxLength(200).IsRequired();
            producto.Property(p => p.PrecioVenta).HasPrecision(14, 2);
            producto.Property(p => p.Costo).HasPrecision(14, 2);
            producto.Property(p => p.PorcentajeIva).HasPrecision(5, 2);
            producto.Property(p => p.Stock).HasPrecision(14, 3);
            producto.Property(p => p.StockMinimo).HasPrecision(14, 3);

            // El código de barras no se puede repetir, y buscar por él debe ser instantáneo.
            producto.HasIndex(p => p.CodigoBarras).IsUnique();
            // El código de balanza tampoco se repite (solo entre los productos que tienen uno).
            producto.Property(p => p.CodigoBalanza).HasMaxLength(CodigoBalanza.MaximoLargo);
            producto.HasIndex(p => p.CodigoBalanza).IsUnique().HasFilter("\"CodigoBalanza\" IS NOT NULL");

            producto.HasIndex(p => p.Nombre);

            // Al eliminar una categoría, sus productos quedan sin categoría (no se borran).
            producto.HasOne(p => p.Categoria).WithMany().HasForeignKey(p => p.CategoriaId).OnDelete(DeleteBehavior.SetNull);
            producto.HasOne(p => p.Proveedor).WithMany().HasForeignKey(p => p.ProveedorId).OnDelete(DeleteBehavior.SetNull);

            // Dos administradores editando el mismo producto: el segundo recibe 409 (ver Producto.Version).
            producto.Property(p => p.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<Cliente>(cliente =>
        {
            cliente.ToTable("clientes");
            cliente.Property(c => c.TipoDocumento).HasConversion<string>().HasMaxLength(30);
            cliente.Property(c => c.NumeroDocumento).HasMaxLength(GuardarClienteDto.MaximoDocumento).IsRequired();
            cliente.Property(c => c.Nombre).HasMaxLength(GuardarClienteDto.MaximoNombre).IsRequired();
            cliente.Property(c => c.Telefono).HasMaxLength(30);
            cliente.Property(c => c.Correo).HasMaxLength(150);
            cliente.Property(c => c.Direccion).HasMaxLength(200);
            cliente.Property(c => c.CupoCredito).HasPrecision(14, 2);
            // El mismo documento no se registra dos veces.
            cliente.HasIndex(c => new { c.TipoDocumento, c.NumeroDocumento }).IsUnique();
            cliente.HasIndex(c => c.Nombre);
        });

        modelBuilder.Entity<AbonoCredito>(abono =>
        {
            abono.ToTable("abonos_credito");
            abono.Property(a => a.Valor).HasPrecision(14, 2);
            abono.Property(a => a.MetodoPago).HasConversion<string>().HasMaxLength(30);
            abono.Property(a => a.Nota).HasMaxLength(RegistrarAbonoDto.MaximoNota);
            // Un cliente con abonos no se puede borrar (igual que con ventas).
            abono.HasOne<Cliente>().WithMany().HasForeignKey(a => a.ClienteId).OnDelete(DeleteBehavior.Restrict);
            abono.HasOne(a => a.Usuario).WithMany().HasForeignKey(a => a.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            abono.HasOne<TurnoCaja>().WithMany().HasForeignKey(a => a.TurnoId).OnDelete(DeleteBehavior.Restrict);
            abono.HasIndex(a => new { a.ClienteId, a.FechaHora });
            abono.HasIndex(a => a.TurnoId);
        });

        modelBuilder.Entity<Proveedor>(proveedor =>
        {
            proveedor.ToTable("proveedores");
            proveedor.Property(p => p.Nombre).HasMaxLength(GuardarProveedorDto.MaximoNombre).IsRequired();
            proveedor.Property(p => p.Nit).HasMaxLength(30);
            proveedor.Property(p => p.Telefono).HasMaxLength(60);
            proveedor.Property(p => p.Contacto).HasMaxLength(100);
            proveedor.Property(p => p.DiasVisita).HasMaxLength(100);
            proveedor.Property(p => p.Notas).HasMaxLength(GuardarProveedorDto.MaximoNotas);
        });

        modelBuilder.Entity<Categoria>(categoria =>
        {
            categoria.ToTable("categorias");
            categoria.Property(c => c.Nombre).HasMaxLength(GuardarCategoriaDto.MaximoNombre).IsRequired();
            categoria.HasIndex(c => c.Nombre).IsUnique();
        });

        modelBuilder.Entity<MovimientoInventario>(movimiento =>
        {
            movimiento.ToTable("movimientos_inventario");
            movimiento.Property(m => m.Tipo).HasConversion<string>().HasMaxLength(30);
            movimiento.Property(m => m.Cantidad).HasPrecision(14, 3);
            movimiento.Property(m => m.Nota).HasMaxLength(AjusteStockDto.MaximoNota);

            // Historial de un producto, del más reciente al más antiguo.
            movimiento.HasIndex(m => new { m.ProductoId, m.FechaHora });

            movimiento.HasOne<Producto>().WithMany().HasForeignKey(m => m.ProductoId).OnDelete(DeleteBehavior.Restrict);
            movimiento.HasOne<Venta>().WithMany().HasForeignKey(m => m.VentaId).OnDelete(DeleteBehavior.Restrict);
            movimiento.HasOne<Usuario>().WithMany().HasForeignKey(m => m.UsuarioId).OnDelete(DeleteBehavior.Restrict);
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
            venta.Property(v => v.MotivoAnulacion).HasMaxLength(AnularVentaDto.MaximoMotivo);
            venta.HasOne<Usuario>().WithMany().HasForeignKey(v => v.AnuladaPorId).OnDelete(DeleteBehavior.Restrict);
            venta.HasOne<Usuario>().WithMany().HasForeignKey(v => v.DescuentoAutorizadoPorId).OnDelete(DeleteBehavior.Restrict);
            venta.HasOne<Usuario>().WithMany().HasForeignKey(v => v.CreditoAutorizadoPorId).OnDelete(DeleteBehavior.Restrict);
            // Un cliente con ventas no se puede borrar.
            venta.HasOne(v => v.Cliente).WithMany().HasForeignKey(v => v.ClienteId).OnDelete(DeleteBehavior.Restrict);

            // Si la caja reenvía la misma venta (por un corte de red), no se guarda dos veces.
            venta.HasIndex(v => v.IdOperacion).IsUnique();
            // Para reportes por fecha y para el cierre de cada caja.
            venta.HasIndex(v => v.FechaHora);
            venta.HasIndex(v => new { v.NumeroCaja, v.FechaHora });

            // Cajero y turno de la venta. No se pueden borrar si tienen ventas.
            venta.HasOne<Usuario>().WithMany().HasForeignKey(v => v.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            venta.HasOne<TurnoCaja>().WithMany().HasForeignKey(v => v.TurnoId).OnDelete(DeleteBehavior.Restrict);

            venta.HasMany(v => v.Detalles)
                .WithOne()
                .HasForeignKey(d => d.VentaId)
                .OnDelete(DeleteBehavior.Cascade);

            venta.HasMany(v => v.Pagos)
                .WithOne()
                .HasForeignKey(p => p.VentaId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VentaPago>(pago =>
        {
            pago.ToTable("ventas_pagos");
            pago.Property(p => p.MetodoPago).HasConversion<string>().HasMaxLength(30);
            pago.Property(p => p.Valor).HasPrecision(14, 2);
            pago.Property(p => p.Referencia).HasMaxLength(PagoDto.MaximoReferencia);
        });

        modelBuilder.Entity<VentaDetalle>(detalle =>
        {
            detalle.ToTable("ventas_detalle");
            detalle.Property(d => d.CodigoBarras).HasMaxLength(50).IsRequired();
            detalle.Property(d => d.Nombre).HasMaxLength(200).IsRequired();
            detalle.Property(d => d.Cantidad).HasPrecision(14, 3);
            detalle.Property(d => d.PrecioUnitario).HasPrecision(14, 2);
            detalle.Property(d => d.CostoUnitario).HasPrecision(14, 2);
            detalle.Property(d => d.PorcentajeIva).HasPrecision(5, 2);
            detalle.Property(d => d.Descuento).HasPrecision(14, 2);
            detalle.Property(d => d.PorcentajeDescuento).HasPrecision(5, 2);
            detalle.Property(d => d.Base).HasPrecision(14, 2);
            detalle.Property(d => d.Iva).HasPrecision(14, 2);
            detalle.Property(d => d.Total).HasPrecision(14, 2);

            // Un producto que ya tiene ventas no se puede borrar de la base de datos (solo desactivar).
            detalle.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Usuario>(usuario =>
        {
            usuario.ToTable("usuarios");
            usuario.Property(u => u.Nombre).HasMaxLength(100).IsRequired();
            usuario.Property(u => u.NombreUsuario).HasMaxLength(30).IsRequired();
            usuario.Property(u => u.ClaveHash).HasMaxLength(200).IsRequired();
            usuario.Property(u => u.Rol).HasConversion<string>().HasMaxLength(30);
            usuario.HasIndex(u => u.NombreUsuario).IsUnique();
        });

        modelBuilder.Entity<Sesion>(sesion =>
        {
            sesion.ToTable("sesiones");
            sesion.Property(s => s.TokenHash).HasMaxLength(64).IsRequired();
            sesion.HasIndex(s => s.TokenHash).IsUnique();
            sesion.HasIndex(s => s.ExpiraEl);
            sesion.HasOne(s => s.Usuario).WithMany().HasForeignKey(s => s.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TurnoCaja>(turno =>
        {
            turno.ToTable("turnos_caja");
            turno.Property(t => t.BaseInicial).HasPrecision(14, 2);
            turno.Property(t => t.TotalVentas).HasPrecision(14, 2);
            turno.Property(t => t.TotalIva).HasPrecision(14, 2);
            turno.Property(t => t.VentasEfectivo).HasPrecision(14, 2);
            turno.Property(t => t.EfectivoEsperado).HasPrecision(14, 2);
            turno.Property(t => t.EfectivoContado).HasPrecision(14, 2);
            turno.Property(t => t.Diferencia).HasPrecision(14, 2);
            turno.Property(t => t.Observaciones).HasMaxLength(500);
            turno.Property(t => t.TotalAnulado).HasPrecision(14, 2);
            turno.Property(t => t.TotalIngresos).HasPrecision(14, 2);
            turno.Property(t => t.TotalRetiros).HasPrecision(14, 2);
            turno.Property(t => t.TotalGastos).HasPrecision(14, 2);
            turno.Property(t => t.TotalAbonos).HasPrecision(14, 2);
            turno.Property(t => t.AbonosEfectivo).HasPrecision(14, 2);

            turno.HasOne(t => t.Usuario).WithMany().HasForeignKey(t => t.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            turno.HasOne(t => t.CerradoPor).WithMany().HasForeignKey(t => t.CerradoPorId).OnDelete(DeleteBehavior.Restrict);

            // Solo un turno abierto por caja, y solo un turno abierto por usuario
            // (la base de datos lo garantiza aunque dos cajas abran al mismo tiempo).
            turno.HasIndex(t => t.NumeroCaja).IsUnique().HasFilter("\"CerradoEl\" IS NULL").HasDatabaseName("IX_turnos_caja_abierto_por_caja");
            turno.HasIndex(t => t.UsuarioId).IsUnique().HasFilter("\"CerradoEl\" IS NULL").HasDatabaseName("IX_turnos_caja_abierto_por_usuario");
            turno.HasIndex(t => t.AbiertoEl);
        });
    }
}
