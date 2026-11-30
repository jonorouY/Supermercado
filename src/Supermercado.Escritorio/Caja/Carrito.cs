using System.Collections.ObjectModel;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Caja;

/// <summary>Los productos de la venta en curso y sus totales.</summary>
public sealed class Carrito
{
    public ObservableCollection<LineaCarrito> Lineas { get; } = [];

    /// <summary>
    /// Identificador de esta venta. Se conserva si hay que reintentar el cobro sin tocar el carrito
    /// (así, si se cortó la red, el servidor no la guarda dos veces), y cambia si el carrito cambia.
    /// </summary>
    public Guid IdOperacion { get; private set; } = Guid.NewGuid();

    public bool EstaVacio => Lineas.Count == 0;

    public decimal Total => Lineas.Sum(l => l.Total);
    public decimal Subtotal => Lineas.Sum(l => l.Valores.Base);
    public decimal TotalIva => Lineas.Sum(l => l.Valores.Iva);
    public decimal CantidadArticulos => Lineas.Sum(l => l.Cantidad);

    public IReadOnlyList<ResumenIvaDto> DesgloseIva =>
        CalculadoraVenta.DesglosarIva(Lineas.Select(l => (l.PorcentajeIva, l.Valores)));

    /// <summary>
    /// Agrega un producto. Si ya estaba en el carrito, le suma la cantidad (y lo devuelve),
    /// así la lista no se llena de líneas repetidas cuando se pasa el mismo producto varias veces.
    /// </summary>
    public LineaCarrito Agregar(ProductoDto producto, decimal cantidad)
    {
        IdOperacion = Guid.NewGuid();
        var existente = Lineas.FirstOrDefault(l => l.ProductoId == producto.Id);
        if (existente is not null)
        {
            existente.Producto = producto; // por si el precio cambió
            existente.Cantidad += cantidad;
            return existente;
        }

        var nueva = new LineaCarrito(producto, cantidad);
        Lineas.Add(nueva);
        return nueva;
    }

    public void Quitar(LineaCarrito linea)
    {
        IdOperacion = Guid.NewGuid();
        Lineas.Remove(linea);
    }

    public void CambiarCantidad(LineaCarrito linea, decimal cantidad)
    {
        IdOperacion = Guid.NewGuid();
        linea.Cantidad = cantidad;
    }

    /// <summary>Pone el precio actual del servidor a una línea (cuando un precio cambió).</summary>
    public void ActualizarProducto(LineaCarrito linea, ProductoDto producto)
    {
        IdOperacion = Guid.NewGuid();
        linea.Producto = producto;
    }

    /// <summary>Vacía el carrito y prepara una venta nueva.</summary>
    public void Nueva()
    {
        Lineas.Clear();
        IdOperacion = Guid.NewGuid();
    }

    public RegistrarVentaDto CrearVenta(int numeroCaja, decimal recibido) => new(
        IdOperacion,
        numeroCaja,
        Lineas.Select(l => new LineaVentaDto(l.ProductoId, l.Cantidad)).ToList(),
        MetodoPago.Efectivo,
        recibido,
        Total);
}
