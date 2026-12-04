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

    private Contratos.Clientes.ClienteDto? _cliente;

    /// <summary>El cliente de la venta (Ctrl+L), o null. Sale en el tiquete.</summary>
    public Contratos.Clientes.ClienteDto? Cliente
    {
        get => _cliente;
        set { _cliente = value; IdOperacion = Guid.NewGuid(); }
    }

    public decimal Total => Lineas.Sum(l => l.Total);
    public decimal Subtotal => Lineas.Sum(l => l.Valores.Base);
    public decimal TotalIva => Lineas.Sum(l => l.Valores.Iva);
    public decimal Unidades => Lineas.Where(l => !l.EsGranel).Sum(l => l.Cantidad);
    public decimal Kilos => Lineas.Where(l => l.EsGranel).Sum(l => l.Cantidad);
    public decimal TotalDescuento => Lineas.Sum(l => l.DescuentoPesos);

    /// <summary>True si algún producto tiene más descuento que el <paramref name="tope"/> (en %) del cajero.</summary>
    public bool PasaDelTope(decimal tope) => Lineas.Any(l => l.PorcentajeDescontado > tope);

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

    public LineaCarrito AgregarComun(ProductoComunDto comun, decimal cantidad, bool cobraIva)
    {
        IdOperacion = Guid.NewGuid();
        var ficha = new ProductoDto(0, "", comun.Nombre, comun.Precio, 0m, cobraIva ? comun.PorcentajeIva : 0m,
            0m, true, DateTimeOffset.UtcNow);
        var nueva = new LineaCarrito(ficha, cantidad, comun);
        Lineas.Add(nueva);
        return nueva;
    }

    /// <summary>Cambia la cantidad. Devuelve true si hubo que quitarle el descuento (ver <see cref="RevisarDescuento"/>).</summary>
    public bool CambiarCantidad(LineaCarrito linea, decimal cantidad)
    {
        IdOperacion = Guid.NewGuid();
        linea.Cantidad = cantidad;
        return RevisarDescuento(linea);
    }

    /// <summary>
    /// Pone el precio actual del servidor a una línea (cuando un precio cambió).
    /// Devuelve true si hubo que quitarle el descuento.
    /// </summary>
    public bool ActualizarProducto(LineaCarrito linea, ProductoDto producto)
    {
        IdOperacion = Guid.NewGuid();
        linea.Producto = producto;
        return RevisarDescuento(linea);
    }

    /// <summary>Pone (o quita, con null) el descuento de una línea.</summary>
    public void PonerDescuento(LineaCarrito linea, DescuentoDto? descuento)
    {
        IdOperacion = Guid.NewGuid();
        linea.Descuento = descuento;
    }

    /// <summary>
    /// Un descuento en pesos no puede ser mayor que lo que vale la línea: si la cantidad o el precio bajaron
    /// tanto que ya no alcanza, se quita (y el cajero lo vuelve a dar si hace falta). Devuelve true si lo quitó.
    /// </summary>
    private static bool RevisarDescuento(LineaCarrito linea)
    {
        if (linea.Descuento is not { Tipo: TipoDescuento.Valor } enPesos || enPesos.Valor <= linea.ValorSinDescuento)
            return false;
        linea.Descuento = null;
        return true;
    }

    /// <summary>Vacía el carrito y prepara una venta nueva.</summary>
    public void Nueva()
    {
        Lineas.Clear();
        _cliente = null;
        IdOperacion = Guid.NewGuid();
    }

    /// <param name="tokenAutorizacion">Sesión del administrador que autorizó descuentos por encima del tope (o null).</param>
    public RegistrarVentaDto CrearVenta(int numeroCaja, IReadOnlyList<PagoDto> pagos, string? tokenAutorizacion = null) => new(
        IdOperacion,
        numeroCaja,
        Lineas.Select(l => l.ParaVenta()).ToList(),
        pagos,
        Total,
        tokenAutorizacion,
        _cliente?.Id);
}
