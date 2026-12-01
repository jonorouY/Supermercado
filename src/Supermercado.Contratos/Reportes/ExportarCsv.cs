using System.Globalization;
using System.Text;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Reportes;

/// <summary>
/// Convierte un reporte en texto CSV para Excel en español: columnas separadas por punto y coma,
/// coma decimal y sin separador de miles (así Excel reconoce los números y se pueden sumar).
/// </summary>
public static class ExportarCsv
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    public static string Reporte(ReporteVentasDto r, IReadOnlyList<CierreResumenDto> cierres)
    {
        var sb = new StringBuilder();

        Fila(sb, "REPORTE DE VENTAS");
        Fila(sb, "Desde", r.Desde.ToString("dd/MM/yyyy", Colombia), "Hasta", r.Hasta.ToString("dd/MM/yyyy", Colombia));
        sb.AppendLine();

        Fila(sb, "RESUMEN");
        Fila(sb, "Total vendido", Numero(r.TotalVentas));
        Fila(sb, "Ventas", r.CantidadVentas.ToString(Colombia));
        Fila(sb, "Ticket promedio", Numero(r.TicketPromedio));
        Fila(sb, "Subtotal sin IVA", Numero(r.Subtotal));
        Fila(sb, "IVA", Numero(r.TotalIva));
        Fila(sb, "Costo de lo vendido", Numero(r.CostoTotal));
        Fila(sb, "Ganancia", Numero(r.Ganancia));
        Fila(sb, "Margen %", Numero(r.MargenPorcentaje));
        Fila(sb, "Descuentos dados", r.VentasConDescuento.ToString(Colombia), Numero(r.TotalDescuentos));
        Fila(sb, "Ventas anuladas (no suman)", r.CantidadAnuladas.ToString(Colombia), Numero(r.TotalAnulado));
        sb.AppendLine();

        Fila(sb, "POR DÍA");
        Fila(sb, "Día", "Ventas", "Total", "Ganancia");
        foreach (var d in r.PorDia)
            Fila(sb, d.Dia.ToString("dd/MM/yyyy", Colombia), d.CantidadVentas.ToString(Colombia), Numero(d.Total), Numero(d.Ganancia));
        sb.AppendLine();

        Fila(sb, "PRODUCTOS");
        Fila(sb, "Código", "Producto", "Cantidad", "Vendido", "Ganancia");
        foreach (var p in r.Productos)
            Fila(sb, Texto(p.CodigoBarras), p.Nombre, Numero(p.Cantidad), Numero(p.Total), Numero(p.Ganancia));
        sb.AppendLine();

        Fila(sb, "POR MEDIO DE PAGO");
        Fila(sb, "Medio", "Ventas", "Total");
        foreach (var m in r.PorMetodoPago)
            Fila(sb, m.MetodoPago.Nombre(), m.CantidadVentas.ToString(Colombia), Numero(m.Total));
        sb.AppendLine();

        Fila(sb, "POR CAJERO");
        Fila(sb, "Cajero", "Ventas", "Total");
        foreach (var c in r.PorCajero)
            Fila(sb, c.Cajero, c.CantidadVentas.ToString(Colombia), Numero(c.Total));
        sb.AppendLine();

        Fila(sb, "IVA POR TARIFA");
        Fila(sb, "Tarifa %", "Base", "IVA", "Total");
        foreach (var i in r.PorIva)
            Fila(sb, Numero(i.Porcentaje), Numero(i.Base), Numero(i.Iva), Numero(i.Total));
        sb.AppendLine();

        Fila(sb, "CIERRES DE CAJA");
        Fila(sb, "Turno", "Caja", "Cajero", "Cerró", "Ventas", "Vendido", "Base", "Esperado", "Contado", "Diferencia", "Observaciones");
        foreach (var c in cierres)
            Fila(sb, c.TurnoId.ToString(Colombia), c.NumeroCaja.ToString(Colombia), c.Cajero,
                c.CerradoEl.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Colombia), c.CantidadVentas.ToString(Colombia),
                Numero(c.TotalVentas), Numero(c.BaseInicial), Numero(c.EfectivoEsperado), Numero(c.EfectivoContado),
                Numero(c.Diferencia), c.Observaciones ?? "");

        return sb.ToString();
    }

    private static string Numero(decimal valor) => valor.ToString("0.##", Colombia);

    /// <summary>
    /// Texto que Excel no debe convertir en número (códigos de barras): sin esto quita los ceros iniciales
    /// ("0770..." → 770...) o muestra los códigos largos como 7,7E+12. Se escribe como la fórmula ="0770...".
    /// </summary>
    private static string Texto(string valor) => "=\"" + valor.Replace("\"", "\"\"") + "\"";

    private static void Fila(StringBuilder sb, params string[] celdas) =>
        sb.AppendLine(string.Join(";", celdas.Select(Celda)));

    /// <summary>Entre comillas si trae punto y coma, comillas o saltos de línea.</summary>
    private static string Celda(string texto)
    {
        if (texto.IndexOfAny([';', '"', '\n', '\r']) < 0)
            return texto;
        return "\"" + texto.Replace("\"", "\"\"") + "\"";
    }
}
