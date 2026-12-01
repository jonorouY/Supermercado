using System.Globalization;
using System.Text;

namespace Supermercado.Contratos.Productos;

/// <summary>
/// Entiende una planilla de productos (Excel o CSV) ya convertida en texto: reconoce las columnas por su
/// nombre (con o sin tildes, en cualquier orden) y lee los números como se escriben en Colombia.
/// </summary>
public static class PlanillaProductos
{
    /// <summary>
    /// Columnas de la plantilla. El inventario no va: los productos nuevos empiezan en 0 y los existentes
    /// conservan el suyo (si un archivo trae la columna, se lee solo para avisar que no se usa).
    /// </summary>
    public static readonly string[] EncabezadosPlantilla =
        ["Código", "Nombre", "Precio", "Costo", "IVA", "Mínimo"];

    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private enum Columna { Codigo, Nombre, Precio, Costo, Iva, Inventario, Minimo }

    private static readonly Dictionary<string, Columna> Sinonimos = new()
    {
        ["codigo"] = Columna.Codigo, ["cod"] = Columna.Codigo, ["codigo de barras"] = Columna.Codigo,
        ["codigobarras"] = Columna.Codigo, ["ean"] = Columna.Codigo, ["referencia"] = Columna.Codigo, ["ref"] = Columna.Codigo,
        ["nombre"] = Columna.Nombre, ["producto"] = Columna.Nombre, ["descripcion"] = Columna.Nombre, ["articulo"] = Columna.Nombre,
        ["precio"] = Columna.Precio, ["precio venta"] = Columna.Precio, ["precio de venta"] = Columna.Precio,
        ["pvp"] = Columna.Precio, ["valor"] = Columna.Precio, ["precioventa"] = Columna.Precio,
        ["costo"] = Columna.Costo, ["precio costo"] = Columna.Costo, ["precio de compra"] = Columna.Costo, ["compra"] = Columna.Costo,
        ["iva"] = Columna.Iva, ["% iva"] = Columna.Iva, ["iva %"] = Columna.Iva, ["impuesto"] = Columna.Iva, ["porcentaje iva"] = Columna.Iva,
        ["inventario"] = Columna.Inventario, ["stock"] = Columna.Inventario, ["existencias"] = Columna.Inventario,
        ["cantidad"] = Columna.Inventario, ["unidades"] = Columna.Inventario,
        ["minimo"] = Columna.Minimo, ["stock minimo"] = Columna.Minimo, ["stockminimo"] = Columna.Minimo,
        ["inventario minimo"] = Columna.Minimo,
    };

    /// <summary>
    /// Convierte las filas en datos para importar. Devuelve también los problemas de las columnas
    /// (por ejemplo, que falte la columna del código). Las filas totalmente vacías se saltan.
    /// </summary>
    /// <param name="primeraFila">Número de fila (como lo ve el usuario en Excel) de la primera fila de datos.</param>
    public static (List<FilaImportacionDto> Filas, List<string> Problemas) Interpretar(
        IReadOnlyList<string?> encabezados, IEnumerable<IReadOnlyList<string?>> filas, int primeraFila = 2)
    {
        var problemas = new List<string>();
        var columnas = new Dictionary<Columna, int>();
        for (var i = 0; i < encabezados.Count; i++)
        {
            var clave = Normalizar(encabezados[i]);
            if (clave.Length > 0 && Sinonimos.TryGetValue(clave, out var columna) && !columnas.ContainsKey(columna))
                columnas[columna] = i;
        }

        if (!columnas.ContainsKey(Columna.Codigo))
            problemas.Add("No se encontró la columna del código de barras (debe llamarse \"Código\").");
        if (!columnas.ContainsKey(Columna.Nombre) && !columnas.ContainsKey(Columna.Precio))
            problemas.Add("No se encontraron las columnas \"Nombre\" ni \"Precio\". Use la plantilla.");
        if (problemas.Count > 0)
            return ([], problemas);

        var resultado = new List<FilaImportacionDto>();
        var numero = primeraFila - 1;
        foreach (var fila in filas)
        {
            numero++;
            string? Celda(Columna c) => columnas.TryGetValue(c, out var i) && i < fila.Count ? Limpiar(fila[i]) : null;

            if (fila.All(c => string.IsNullOrWhiteSpace(c)))
                continue;

            var errores = new List<string>();
            var precio = LeerPrecio(Celda(Columna.Precio), "precio", errores);
            var costo = LeerPrecio(Celda(Columna.Costo), "costo", errores);
            var iva = LeerIva(Celda(Columna.Iva), errores);
            var stock = LeerCantidad(Celda(Columna.Inventario), "inventario", errores);
            var minimo = LeerCantidad(Celda(Columna.Minimo), "mínimo", errores);

            resultado.Add(new FilaImportacionDto(numero, Celda(Columna.Codigo), Celda(Columna.Nombre), precio, costo, iva,
                stock, minimo, errores.Count > 0 ? string.Join(" ", errores) : null));
        }

        return (resultado, problemas);
    }

    /// <summary>"2800", "2.800", "$ 2.800", "2800,50". El punto solo es de miles si va seguido de 3 dígitos.</summary>
    public static decimal? LeerPrecio(string? texto, string campo, List<string> errores)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var limpio = texto.Replace("$", "").Replace(" ", "").Replace(" ", "").Trim();

        // "2800.5" o "2800.50" (punto decimal de Excel en inglés): se acepta como decimal.
        var partes = limpio.Split(',')[0].Split('.');
        if (!limpio.Contains(',') && partes.Length == 2 && partes[1].Length is 1 or 2)
            limpio = limpio.Replace('.', ',');
        else if (partes.Skip(1).Any(p => p.Length != 3))
        {
            errores.Add($"El {campo} \"{texto}\" no es un número válido.");
            return null;
        }

        if (decimal.TryParse(limpio, NumberStyles.Number, Colombia, out var valor) && valor >= 0)
            return Math.Round(valor, 2);
        errores.Add($"El {campo} \"{texto}\" no es un número válido.");
        return null;
    }

    /// <summary>"12", "12,5" o "12.5" (en cantidades el punto siempre es decimal).</summary>
    public static decimal? LeerCantidad(string? texto, string campo, List<string> errores)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var limpio = texto.Replace(" ", "").Trim().Replace('.', ',');
        if (decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, Colombia, out var valor))
            return Math.Round(valor, 3);
        errores.Add($"El {campo} \"{texto}\" no es un número válido.");
        return null;
    }

    /// <summary>"19", "19%", "19 %" o 0,19 (celda de Excel con formato de porcentaje).</summary>
    public static decimal? LeerIva(string? texto, List<string> errores)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var limpio = texto.Replace("%", "").Replace(" ", "").Trim().Replace('.', ',');
        if (!decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint, Colombia, out var valor))
        {
            errores.Add($"El IVA \"{texto}\" no es válido. Escriba 19, 5 o 0.");
            return null;
        }
        if (valor > 0 && valor < 1 && !texto.Contains('%'))
            valor *= 100; // 0,19 = 19 %
        return Math.Round(valor, 2);
    }

    private static string? Limpiar(string? texto)
    {
        var limpio = texto?.Trim();
        return string.IsNullOrEmpty(limpio) ? null : limpio;
    }

    /// <summary>Minúsculas, sin tildes ni espacios dobles: "Código de Barras" → "codigo de barras".</summary>
    private static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return "";
        var sb = new StringBuilder();
        foreach (var c in texto.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace(" (%)", "").Replace("(%)", "").Trim();
    }
}
