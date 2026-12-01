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

    /// <summary>Crea la plantilla de Excel con los títulos, dos ejemplos y las instrucciones.</summary>
    public static void CrearPlantilla(string ruta)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.Worksheets.Add("Productos");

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
            ["7702001000011", "Arroz Diana 500 g", 2800, 2100, 0, 24, 6],
            ["0770200100028", "Gaseosa Cola 1,5 L", 5900, 4200, 19, 12, 4],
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
        hoja.Range(2, 1, 3, 7).Style.Font.FontColor = XLColor.Gray;
        hoja.Columns().AdjustToContents();
        hoja.Column(2).Width = 40;
        hoja.SheetView.FreezeRows(1);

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
            "• Inventario: unidades que hay hoy (solo para productos nuevos). Para kilos use coma: 12,5.",
            "• Mínimo: con cuántas unidades avisa que hay que pedir (0 = no avisar).",
            "",
            "Si el código YA EXISTE en el programa, se actualiza lo que venga escrito en la fila",
            "(nombre, precio, costo, IVA, mínimo). Lo que deje vacío no se cambia.",
            "El inventario de un producto que ya existe NO se cambia al importar: para eso use F8 → F3.",
            "",
            "Antes de guardar, el programa muestra qué productos se crean, cuáles se actualizan y cuáles tienen errores.",
        ];
        for (var i = 0; i < lineas.Length; i++)
            ayuda.Cell(i + 1, 1).Value = lineas[i];
        ayuda.Cell(1, 1).Style.Font.Bold = true;
        ayuda.Cell(1, 1).Style.Font.FontSize = 14;
        ayuda.Column(1).Width = 110;

        libro.SaveAs(ruta);
    }
}
