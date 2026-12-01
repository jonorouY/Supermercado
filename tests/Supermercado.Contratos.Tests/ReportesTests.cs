using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public class ReportesTests
{
    private static ReporteVentasDto Reporte() => new(
        new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2),
        CantidadVentas: 3, TotalVentas: 30_000m, Subtotal: 25_210.08m, TotalIva: 4_789.92m,
        CostoTotal: 18_000m, Ganancia: 12_000m, CantidadAnuladas: 1, TotalAnulado: 5_000m,
        PorDia: [new VentasPorDiaDto(new DateOnly(2026, 12, 1), 3, 30_000m, 12_000m)],
        PorMetodoPago: [new VentasPorMetodoDto(MetodoPago.Nequi, 3, 30_000m)],
        PorCajero: [new VentasPorCajeroDto("Ana; la de la mañana", 3, 30_000m)],
        PorIva: [new ResumenIvaDto(19m, 25_210.08m, 4_789.92m, 30_000m)],
        Productos: [new ProductoVendidoDto(1, "0770200", "Gaseosa \"Cola\" 1,5 L", 1.5m, 30_000m, 12_000m)]);

    [Fact]
    public void El_margen_y_el_ticket_promedio_se_calculan()
    {
        var r = Reporte();
        Assert.Equal(40m, r.MargenPorcentaje);
        Assert.Equal(10_000m, r.TicketPromedio);
        Assert.Equal(0m, (r with { TotalVentas = 0, CantidadVentas = 0 }).MargenPorcentaje);
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-01", true)]
    [InlineData("2026-12-02", "2026-12-01", false)]
    [InlineData("2026-01-01", "2026-12-31", true)]
    [InlineData("2025-01-01", "2026-12-31", false)]
    public void El_rango_se_valida(string desde, string hasta, bool valido)
    {
        Assert.Equal(valido, RangoReporte.Revisar(DateOnly.Parse(desde), DateOnly.Parse(hasta)) is null);
    }

    [Fact]
    public void El_csv_sirve_para_Excel_en_espanol()
    {
        var csv = ExportarCsv.Reporte(Reporte(), []);

        Assert.Contains("Total vendido;30000", csv);          // sin separador de miles
        Assert.Contains("Subtotal sin IVA;25210,08", csv);     // coma decimal
        Assert.Contains("\"Ana; la de la mañana\";3;30000", csv);          // el ; va entre comillas
        Assert.Contains("\"Gaseosa \"\"Cola\"\" 1,5 L\";1,5;30000;12000", csv); // comillas dobladas
        Assert.Contains("\"=\"\"0770200\"\"\";", csv); // el código queda como texto: Excel no le quita el 0
        Assert.Contains("Nequi;3;30000", csv);
    }
}
