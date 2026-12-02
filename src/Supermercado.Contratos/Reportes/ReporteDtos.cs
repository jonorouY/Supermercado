using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Reportes;

/// <summary>
/// Reporte de ventas entre dos fechas (incluidas). No cuenta las ventas anuladas (se informan aparte).
/// Ganancia = lo vendido − (cantidad × costo que tenía el producto al venderlo).
/// </summary>
public sealed record ReporteVentasDto(
    DateOnly Desde,
    DateOnly Hasta,
    int CantidadVentas,
    decimal TotalVentas,
    decimal Subtotal,
    decimal TotalIva,
    decimal CostoTotal,
    decimal Ganancia,
    int CantidadAnuladas,
    decimal TotalAnulado,
    IReadOnlyList<VentasPorDiaDto> PorDia,
    IReadOnlyList<VentasPorMetodoDto> PorMetodoPago,
    IReadOnlyList<VentasPorCajeroDto> PorCajero,
    IReadOnlyList<ResumenIvaDto> PorIva,
    IReadOnlyList<ProductoVendidoDto> Productos,
    decimal TotalDescuentos = 0,
    int VentasConDescuento = 0,
    IReadOnlyList<VentasPorHoraDto>? PorHora = null,
    int ProductosSinVentas = 0,
    IReadOnlyList<string>? EjemplosSinVentas = null,
    IReadOnlyList<VentasPorCategoriaDto>? PorCategoria = null)
{
    /// <summary>Ganancia como porcentaje de lo vendido.</summary>
    public decimal MargenPorcentaje => TotalVentas == 0 ? 0 : Math.Round(Ganancia * 100 / TotalVentas, 1);

    public decimal TicketPromedio => CantidadVentas == 0 ? 0 : Math.Round(TotalVentas / CantidadVentas, 0);
}

public sealed record VentasPorDiaDto(DateOnly Dia, int CantidadVentas, decimal Total, decimal Ganancia);

public sealed record VentasPorMetodoDto(MetodoPago MetodoPago, int CantidadVentas, decimal Total);

/// <summary>Ventas hechas en una hora del día (0 a 23, hora del PC servidor), sumando todos los días del periodo.</summary>
public sealed record VentasPorHoraDto(int Hora, int CantidadVentas, decimal Total);

/// <param name="Anuladas">Ventas de este cajero que se anularon en el periodo (no suman en el total).</param>
/// <param name="PorMetodoPago">Cuánto recibió este cajero por cada medio de pago.</param>
/// <param name="NumeroCaja">La caja donde más vendió.</param>
public sealed record VentasPorCajeroDto(string Cajero, int CantidadVentas, decimal Total, int Anuladas = 0,
    IReadOnlyList<VentasPorMetodoDto>? PorMetodoPago = null, int? NumeroCaja = null)
{
    public decimal TicketPromedio => CantidadVentas == 0 ? 0 : Math.Round(Total / CantidadVentas, 0);
}

/// <summary>Un producto vendido en el periodo (con el nombre que tiene hoy).</summary>
public sealed record ProductoVendidoDto(int ProductoId, string CodigoBarras, string Nombre, decimal Cantidad, decimal Total,
    decimal Ganancia);
/// <summary>
/// Lo vendido de una categoría en el periodo. <see cref="CategoriaId"/> null = productos sin categoría.
/// La categoría es la que el producto tiene hoy (si se cambió, sus ventas viejas cuentan en la nueva).
/// </summary>
public sealed record VentasPorCategoriaDto(int? CategoriaId, string Nombre, int Productos, decimal Cantidad, decimal Total,
    decimal Ganancia)
{
    public const string SinCategoria = "Sin categoría";

    public decimal MargenPorcentaje => Total == 0 ? 0 : Math.Round(Ganancia * 100 / Total, 1);
}


/// <summary>Un cierre de caja, para el historial de cierres.</summary>
public sealed record CierreResumenDto(
    long TurnoId,
    int NumeroCaja,
    string Cajero,
    DateTimeOffset AbiertoEl,
    DateTimeOffset CerradoEl,
    string? CerradoPor,
    int CantidadVentas,
    decimal TotalVentas,
    decimal BaseInicial,
    decimal EfectivoEsperado,
    decimal EfectivoContado,
    decimal Diferencia,
    string? Observaciones);

public static class RangoReporte
{
    /// <summary>Máximo de días que se pueden pedir en un reporte (un año).</summary>
    public const int MaximoDias = 366;

    public static string? Revisar(DateOnly desde, DateOnly hasta)
    {
        if (hasta < desde)
            return "La fecha final no puede ser antes de la inicial.";
        if (hasta.DayNumber - desde.DayNumber + 1 > MaximoDias)
            return $"El reporte puede abarcar máximo {MaximoDias} días.";
        return null;
    }
}
