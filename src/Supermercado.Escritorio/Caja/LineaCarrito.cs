using System.ComponentModel;
using System.Globalization;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Caja;

/// <summary>Un producto en el carrito de la caja. Avisa a la pantalla cuando cambia.</summary>
public sealed class LineaCarrito(ProductoDto producto, decimal cantidad, ProductoComunDto? comun = null) : INotifyPropertyChanged
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private ProductoDto _producto = producto;
    private decimal _cantidad = cantidad;
    private DescuentoDto? _descuento;
    private int _numero;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Numero
    {
        get => _numero;
        set
        {
            if (_numero == value)
                return;
            _numero = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Numero)));
        }
    }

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

    /// <summary>Descuento que le dio el cajero a este producto (null si no tiene).</summary>
    public DescuentoDto? Descuento
    {
        get => _descuento;
        set { _descuento = value; AvisarTodo(); }
    }

    public int ProductoId => _producto.Id;
    public ProductoComunDto? Comun => comun;
    public bool EsGranel => Comun is null && (Producto.EsGranel || Producto.CodigoBalanza is not null);
    public string CodigoBarras => _producto.CodigoBarras;
    public string Nombre => _producto.Nombre;
    public decimal PrecioUnitario => _producto.PrecioVenta;
    public decimal PorcentajeIva => _producto.PorcentajeIva;
    public string Identificador => Comun is not null ? "Producto común" : EsGranel ? $"{CodigoBarras} · Granel" : CodigoBarras;
    public string TextoCantidad => EsGranel ? $"{Cantidad:0.###} kg" : $"{Cantidad:0.###}";
    public string TextoPrecio => PrecioUnitario.ToString("C0", Colombia) + (EsGranel ? " /kg" : "");
    public LineaVentaDto ParaVenta() => new(ProductoId, Cantidad, Descuento, Comun);

    /// <summary>Precio × cantidad, antes del descuento.</summary>
    public decimal ValorSinDescuento => CalculadoraVenta.ValorSinDescuento(PrecioUnitario, Cantidad);

    /// <summary>Pesos que se descuentan (0 si no tiene descuento).</summary>
    public decimal DescuentoPesos => CalculadoraVenta.CalcularDescuento(ValorSinDescuento, _descuento);

    /// <summary>Qué porcentaje de la línea se está descontando (para revisar el tope del cajero).</summary>
    public decimal PorcentajeDescontado => CalculadoraVenta.PorcentajeDescontado(ValorSinDescuento, DescuentoPesos);

    /// <summary>Para la columna "Desc." de la pantalla: "-10 %" o "-$2.000" (vacío si no tiene).</summary>
    public string TextoDescuento => _descuento is null
        ? ""
        : _descuento.Tipo == TipoDescuento.Porcentaje
            ? $"-{_descuento.Valor:0.##} %"
            : "-" + DescuentoPesos.ToString("C0", Colombia);

    public ValoresLinea Valores => CalculadoraVenta.CalcularLinea(PrecioUnitario, Cantidad, PorcentajeIva, DescuentoPesos);
    public decimal Total => Valores.Total;

    // string.Empty = "cambiaron todos los valores", así se refrescan cantidad, total, etc. de una vez.
    private void AvisarTodo() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
