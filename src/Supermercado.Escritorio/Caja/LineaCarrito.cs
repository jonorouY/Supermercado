using System.ComponentModel;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Caja;

/// <summary>Un producto en el carrito de la caja. Avisa a la pantalla cuando cambia.</summary>
public sealed class LineaCarrito(ProductoDto producto, decimal cantidad) : INotifyPropertyChanged
{
    private ProductoDto _producto = producto;
    private decimal _cantidad = cantidad;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ProductoDto Producto
    {
        get => _producto;
        set { _producto = value; AvisarTodo(); }
    }

    public decimal Cantidad
    {
        get => _cantidad;
        set { _cantidad = value; AvisarTodo(); }
    }

    public int ProductoId => _producto.Id;
    public string CodigoBarras => _producto.CodigoBarras;
    public string Nombre => _producto.Nombre;
    public decimal PrecioUnitario => _producto.PrecioVenta;
    public decimal PorcentajeIva => _producto.PorcentajeIva;

    public ValoresLinea Valores => CalculadoraVenta.CalcularLinea(PrecioUnitario, Cantidad, PorcentajeIva);
    public decimal Total => Valores.Total;

    // string.Empty = "cambiaron todos los valores", así se refrescan cantidad, total, etc. de una vez.
    private void AvisarTodo() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
