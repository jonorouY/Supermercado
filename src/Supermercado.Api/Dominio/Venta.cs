using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Dominio;

/// <summary>
/// Una venta hecha en una caja. Se guarda en la tabla "ventas" y sus productos en "ventas_detalle".
/// Más adelante se le agrega el cliente.
/// </summary>
public class Venta
{
    /// <summary>Número de la venta (consecutivo que pone la base de datos).</summary>
    public long Id { get; set; }

    /// <summary>Identificador que inventó la caja, para no guardar la misma venta dos veces.</summary>
    public Guid IdOperacion { get; set; }

    public DateTimeOffset FechaHora { get; set; }

    public int NumeroCaja { get; set; }

    /// <summary>Cajero que hizo la venta. Vacío en las ventas hechas antes de que existieran los usuarios.</summary>
    public int? UsuarioId { get; set; }

    /// <summary>Turno de caja en el que se hizo. Vacío en las ventas anteriores a los turnos.</summary>
    public long? TurnoId { get; set; }

    /// <summary>Suma de las bases (sin IVA).</summary>
    public decimal Subtotal { get; set; }

    public decimal TotalIva { get; set; }

    public decimal Total { get; set; }

    /// <summary>El medio con que se pagó, o Mixto si se usaron varios (el detalle está en <see cref="Pagos"/>).</summary>
    public MetodoPago MetodoPago { get; set; }

    /// <summary>Todo lo que entregó el cliente, sumando todos los medios.</summary>
    public decimal Recibido { get; set; }

    public decimal Cambio { get; set; }

    /// <summary>Cuándo se anuló (null: la venta está vigente). Una venta anulada no cuenta en el cierre.</summary>
    public DateTimeOffset? AnuladaEl { get; set; }

    /// <summary>El administrador que la anuló.</summary>
    public int? AnuladaPorId { get; set; }

    public string? MotivoAnulacion { get; set; }

    /// <summary>
    /// Administrador que autorizó descuentos por encima del tope del cajero (null si no hizo falta,
    /// o si el que vendió era administrador).
    /// </summary>
    public int? DescuentoAutorizadoPorId { get; set; }

    /// <summary>Administrador que autorizó fiar por encima del cupo del cliente (null si no hizo falta).</summary>
    public int? CreditoAutorizadoPorId { get; set; }

    /// <summary>El cliente de la venta (opcional): sale en el tiquete y servirá para la factura electrónica.</summary>
    public int? ClienteId { get; set; }

    public Cliente? Cliente { get; set; }

    public List<VentaDetalle> Detalles { get; set; } = [];

    /// <summary>Cuánto se pagó con cada medio (efectivo ya sin el cambio). Suman el total de la venta.</summary>
    public List<VentaPago> Pagos { get; set; } = [];
}

/// <summary>
/// Lo que se pagó con un medio dentro de una venta (tabla "ventas_pagos"). Una venta con pago mixto
/// tiene varios; una venta normal tiene uno.
/// </summary>
public class VentaPago
{
    public long Id { get; set; }

    public long VentaId { get; set; }

    public MetodoPago MetodoPago { get; set; }

    /// <summary>Valor que quedó pagado con este medio. En efectivo, ya sin el cambio.</summary>
    public decimal Valor { get; set; }

    /// <summary>Número de aprobación del datáfono o de la transferencia (opcional).</summary>
    public string? Referencia { get; set; }
}

/// <summary>
/// Un producto dentro de una venta. Guarda una copia del nombre, precio e IVA de ese momento,
/// para que la venta no cambie si después se modifica el producto.
/// </summary>
public class VentaDetalle
{
    public long Id { get; set; }

    public long VentaId { get; set; }

    public int? ProductoId { get; set; }

    public Producto? Producto { get; set; }

    public string CodigoBarras { get; set; } = "";

    public string Nombre { get; set; } = "";

    public decimal Cantidad { get; set; }

    /// <summary>Precio por unidad con IVA incluido.</summary>
    public decimal PrecioUnitario { get; set; }

    /// <summary>
    /// Costo del producto al momento de la venta (para calcular la ganancia aunque después cambie).
    /// Null en ventas hechas antes de que existiera: los reportes usan el costo actual del producto.
    /// </summary>
    public decimal? CostoUnitario { get; set; }

    public decimal PorcentajeIva { get; set; }

    /// <summary>Pesos descontados en esta línea (0 si no tuvo). Base, Iva y Total ya lo tienen restado.</summary>
    public decimal Descuento { get; set; }

    /// <summary>El porcentaje que escribió el cajero, si el descuento fue en %; null si fue en pesos o no hubo.</summary>
    public decimal? PorcentajeDescuento { get; set; }

    public decimal Base { get; set; }

    public decimal Iva { get; set; }

    public decimal Total { get; set; }
}
