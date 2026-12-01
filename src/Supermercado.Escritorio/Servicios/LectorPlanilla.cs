using System.Globalization;
using System.IO;
using System.Text;
using ClosedXML.Excel;
using Supermercado.Contratos.Productos;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Lee una planilla de productos (.xlsx de Excel, o .csv) y la convierte en texto para
/// <see cref="PlanillaProductos"/>. También crea la plantilla para llenar.
/// </summary>
public static class LectorPlanilla
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    static LectorPlanilla() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public sealed record Planilla(IReadOnlyList<string?> Encabezados, IReadOnlyList<IReadOnlyList<string?>> Filas, int PrimeraFila);

    public static Planilla Leer(string ruta) =>
        Path.GetExtension(ruta).ToLowerInvariant() switch
        {
            ".xlsx" or ".xlsm" => LeerExcel(ruta),
            ".csv" or ".txt" => LeerCsv(ruta),
            _ => throw new InvalidDataException("Use un archivo de Excel (.xlsx) o .csv. Los .xls viejos: ábralos en Excel y guárdelos como .xlsx."),
        };

    private static Planilla LeerExcel(string ruta)
    {
        using var flujo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); // aunque esté abierto en Excel
        using var libro = new XLWorkbook(flujo);
        var hoja = libro.Worksheets.First();
        var usado = hoja.RangeUsed();
        if (usado is null)
            return new([], [], 2);

        var filas = usado.Rows().ToList();
        // La fila de títulos es la primera que tenga algo escrito.
        var titulos = filas[0];
        var ultimaColumna = usado.LastColumn().ColumnNumber();
        var primeraColumna = usado.FirstColumn().ColumnNumber();

        string? Texto(IXLCell celda) => celda.DataType switch
        {
            XLDataType.Blank => null,
            // Sin separador de miles y con coma decimal, igual que se escribiría a mano.
            XLDataType.Number => celda.GetDouble().ToString("0.######", Colombia),
            XLDataType.Boolean => celda.GetBoolean() ? "1" : "0",
            _ => celda.GetFormattedString(),
        };

        IReadOnlyList<string?> Fila(IXLRangeRow fila) =>
            Enumerable.Range(primeraColumna, ultimaColumna - primeraColumna + 1)
                .Select(c => Texto(hoja.Cell(fila.RowNumber(), c)))
                .ToList();

        return new(Fila(titulos), filas.Skip(1).Select(Fila).ToList(), titulos.RowNumber() + 1);
    }

    private static Planilla LeerCsv(string ruta)
    {
        var bytes = File.ReadAllBytes(ruta);
        string texto;
        try
        {
            // UTF-8 (con o sin BOM); si tiene letras que no son UTF-8, es el formato de Excel en Windows (ANSI).
            texto = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('﻿');
        }
        catch (DecoderFallbackException)
        {
            texto = Encoding.GetEncoding(1252).GetString(bytes);
        }

        var lineas = texto.Replace("\r\n", "\n").Split('\n');
        var primera = lineas.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        var separador = primera.Count(c => c == ';') >= primera.Count(c => c == ',') ? ';' : ',';

        var filas = new List<IReadOnlyList<string?>>();
        var inicio = Array.IndexOf(lineas, primera);
        for (var i = inicio; i < lineas.Length; i++)
            filas.Add(PartirLinea(lineas[i], separador));

        return filas.Count == 0 ? new([], [], 2) : new(filas[0], filas.Skip(1).ToList(), inicio + 2);
    }

    /// <summary>Parte una línea CSV respetando las comillas ("a;b" es una sola celda).</summary>
    private static List<string?> PartirLinea(string linea, char separador)
    {
        var celdas = new List<string?>();
        var actual = new StringBuilder();
        var entreComillas = false;
        for (var i = 0; i < linea.Length; i++)
        {
            var c = linea[i];
            if (c == '"')
            {
                if (entreComillas && i + 1 < linea.Length && linea[i + 1] == '"')
                {
                    actual.Append('"');
                    i++;
                }
                else
                {
                    entreComillas = !entreComillas;
                }
            }
            else if (c == separador && !entreComillas)
            {
                celdas.Add(actual.ToString());
                actual.Clear();
            }
            else
            {
                actual.Append(c);
            }
        }
        celdas.Add(actual.ToString());

        // ="0770..." (código guardado como texto para Excel) → 0770...
        return celdas.Select(c => c is ['=', '"', .., '"'] ? c[2..^1] : c).ToList<string?>();
    }

    /// <summary>Columna informativa al exportar: el lector no la reconoce, así que no se importa.</summary>
    public const string ColumnaStockInformativo = "Stock actual (no se importa)";

    /// <summary>
    /// Crea la plantilla de Excel con los títulos y las instrucciones. Sin productos trae dos ejemplos;
    /// con productos (exportar "mis productos") trae una fila por producto, lista para editar y reimportar.
    /// </summary>
    public static void CrearPlantilla(string ruta, IReadOnlyList<ProductoDto>? productos = null)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.Worksheets.Add("Productos");

        if (productos is not null)
        {
            EscribirProductos(hoja, productos);
            AgregarInstrucciones(libro);
            libro.SaveAs(ruta);
            return;
        }

        for (var i = 0; i < PlanillaProductos.EncabezadosPlantilla.Length; i++)
            hoja.Cell(1, i + 1).Value = PlanillaProductos.EncabezadosPlantilla[i];
        var titulos = hoja.Range(1, 1, 1, PlanillaProductos.EncabezadosPlantilla.Length);
        titulos.Style.Font.Bold = true;
        titulos.Style.Fill.BackgroundColor = XLColor.FromHtml("#2B3A4A");
        titulos.Style.Font.FontColor = XLColor.White;

        // El código como texto: así Excel no le quita los ceros del inicio ni lo vuelve 7,7E+12.
        hoja.Column(1).Style.NumberFormat.Format = "@";

        object[][] ejemplos =
        [
            ["7702001000011", "Arroz Diana 500 g", 2800, 2100, 0, 6],
            ["0770200100028", "Gaseosa Cola 1,5 L", 5900, 4200, 19, 4],
        ];
        for (var f = 0; f < ejemplos.Length; f++)
            for (var c = 0; c < ejemplos[f].Length; c++)
            {
                var celda = hoja.Cell(f + 2, c + 1);
                if (ejemplos[f][c] is string texto)
                    celda.Value = texto;
                else
                    celda.Value = Convert.ToDouble(ejemplos[f][c], CultureInfo.InvariantCulture);
            }
        hoja.Range(2, 1, 3, PlanillaProductos.EncabezadosPlantilla.Length).Style.Font.FontColor = XLColor.Gray;
        hoja.Columns().AdjustToContents();
        hoja.Column(2).Width = 40;
        hoja.SheetView.FreezeRows(1);

        AgregarInstrucciones(libro);
        libro.SaveAs(ruta);
    }

    private static void Titulos(IXLWorksheet hoja)
    {
        for (var i = 0; i < PlanillaProductos.EncabezadosPlantilla.Length; i++)
            hoja.Cell(1, i + 1).Value = PlanillaProductos.EncabezadosPlantilla[i];
        var titulos = hoja.Range(1, 1, 1, PlanillaProductos.EncabezadosPlantilla.Length);
        titulos.Style.Font.Bold = true;
        titulos.Style.Fill.BackgroundColor = XLColor.FromHtml("#2B3A4A");
        titulos.Style.Font.FontColor = XLColor.White;
        hoja.Column(1).Style.NumberFormat.Format = "@"; // código como texto
    }

    /// <summary>Una fila por producto, en el orden de la plantilla, más el stock actual (solo para ver).</summary>
    private static void EscribirProductos(IXLWorksheet hoja, IReadOnlyList<ProductoDto> productos)
    {
        Titulos(hoja);
        var columnaStock = PlanillaProductos.EncabezadosPlantilla.Length + 1;
        var tituloStock = hoja.Cell(1, columnaStock);
        tituloStock.Value = ColumnaStockInformativo;
        tituloStock.Style.Font.Bold = true;
        tituloStock.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9D9D9");

        var fila = 2;
        foreach (var p in productos.OrderBy(p => p.Nombre, StringComparer.CurrentCultureIgnoreCase))
        {
            hoja.Cell(fila, 1).Value = p.CodigoBarras;
            hoja.Cell(fila, 2).Value = p.Nombre;
            hoja.Cell(fila, 3).Value = (double)p.PrecioVenta;
            hoja.Cell(fila, 4).Value = (double)p.Costo;
            hoja.Cell(fila, 5).Value = (double)p.PorcentajeIva;
            hoja.Cell(fila, 6).Value = (double)p.StockMinimo;
            hoja.Cell(fila, columnaStock).Value = (double)p.Stock;
            fila++;
        }

        if (fila > 2)
        {
            hoja.Range(2, 3, fila - 1, 4).Style.NumberFormat.Format = "#,##0";
            hoja.Range(2, columnaStock, fila - 1, columnaStock).Style.Font.FontColor = XLColor.Gray;
        }
        hoja.Columns().AdjustToContents();
        hoja.Column(2).Width = Math.Max(hoja.Column(2).Width, 40);
        hoja.SheetView.FreezeRows(1);
        hoja.RangeUsed()?.SetAutoFilter();
    }

    private static void AgregarInstrucciones(XLWorkbook libro)
    {
        var ayuda = libro.Worksheets.Add("Instrucciones");
        string[] lineas =
        [
            "Cómo llenar la plantilla",
            "",
            "• Una fila por producto. Borre las dos filas de ejemplo (en gris).",
            "• Código: el código de barras (o un código interno). Obligatorio.",
            "• Nombre, Precio e IVA: obligatorios para productos nuevos.",
            "• Precio y Costo: en pesos, sin letras (2800 o 2.800). El precio incluye el IVA.",
            "• IVA: 19, 5 o 0.",
            "• Mínimo: con cuántas unidades avisa que hay que pedir (0 = no avisar). Para kilos use coma: 2,5.",
            "",
            "Si el código YA EXISTE en el programa, se actualiza lo que venga escrito en la fila",
            "(nombre, precio, costo, IVA, mínimo). Lo que deje vacío no se cambia.",
            "",
            "El inventario NO se carga desde aquí: los productos nuevos empiezan en 0 y los que ya existen",
            "conservan el suyo. Para registrar lo que hay use en el programa F8 → F3 (llegó mercancía o conteo físico).",
            "",
            "Antes de guardar, el programa muestra qué productos se crean, cuáles se actualizan y cuáles tienen errores.",
            "",
            "Si descargó \"mis productos\": cambie lo que necesite (por ejemplo los precios) y vuelva a importar el",
            "archivo. Solo se actualizan los que cambiaron. La columna gris \"" + ColumnaStockInformativo + "\" es solo para ver.",
        ];
        for (var i = 0; i < lineas.Length; i++)
            ayuda.Cell(i + 1, 1).Value = lineas[i];
        ayuda.Cell(1, 1).Style.Font.Bold = true;
        ayuda.Cell(1, 1).Style.Font.FontSize = 14;
        ayuda.Column(1).Width = 110;
    }
}
