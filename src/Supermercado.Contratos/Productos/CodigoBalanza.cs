namespace Supermercado.Contratos.Productos;

/// <summary>
/// Cómo arma la balanza el código de barras de sus etiquetas (EAN-13). Se configura en F10 y es igual para
/// todas las cajas. Por defecto, el formato más común:
/// <code>
///   2 | 00001 | 0 | 00755 | 3
///   │    │     │     │     └ dígito de control
///   │    │     │     └ peso: 00755 = 0,755 kg (3 decimales)
///   │    │     └ relleno (lo que sobra hasta 13 dígitos)
///   │    └ código de balanza del producto (PLU)
///   └ prefijo: los códigos que empiezan así son de balanza
/// </code>
/// </summary>
public sealed record FormatoBalanza(string Prefijo = "2", int DigitosCodigo = 5, int DigitosPeso = 5, int DecimalesPeso = 3)
{
    public const int LargoEan13 = 13;

    public static FormatoBalanza PorDefecto { get; } = new();

    /// <summary>Dígitos de relleno entre el código y el peso.</summary>
    public int DigitosRelleno => LargoEan13 - 1 - (Prefijo?.Length ?? 0) - DigitosCodigo - DigitosPeso;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(Prefijo) || Prefijo.Length > 3 || !Prefijo.All(char.IsAsciiDigit))
            errores[nameof(Prefijo)] = ["El prefijo de la balanza debe ser de 1 a 3 números (normalmente 2)."];
        if (DigitosCodigo is < 1 or > 6)
            errores[nameof(DigitosCodigo)] = ["El código del producto en la balanza debe tener de 1 a 6 dígitos."];
        if (DigitosPeso is < 4 or > 6)
            errores[nameof(DigitosPeso)] = ["El peso en la etiqueta debe tener de 4 a 6 dígitos."];
        if (DecimalesPeso is < 0 or > 3 || DecimalesPeso >= DigitosPeso)
            errores[nameof(DecimalesPeso)] = ["Los decimales del peso deben ser de 0 a 3 (normalmente 3: gramos)."];
        if (errores.Count == 0 && DigitosRelleno < 0)
            errores[nameof(DigitosCodigo)] = ["Prefijo + código + peso no caben en los 13 dígitos del código de barras."];
        return errores;
    }
}

/// <summary>Lo que trae la etiqueta de la balanza: qué producto y cuánto pesa.</summary>
public sealed record LecturaBalanza(string CodigoProducto, decimal Peso);

/// <summary>Lee los códigos de barras que imprime la balanza y los códigos de balanza (PLU) de los productos.</summary>
public static class CodigoBalanza
{
    public const int MaximoLargo = 6;

    /// <summary>
    /// Si <paramref name="codigo"/> es una etiqueta de balanza (13 números con el prefijo configurado),
    /// devuelve el producto y el peso; si no lo es, null. <paramref name="error"/> dice si parecía de balanza
    /// pero se leyó mal (dígito de control incorrecto o peso cero).
    /// </summary>
    public static LecturaBalanza? Interpretar(string? codigo, FormatoBalanza formato, out string? error)
    {
        error = null;
        codigo = codigo?.Trim() ?? "";
        if (codigo.Length != FormatoBalanza.LargoEan13 || !codigo.All(char.IsAsciiDigit)
            || formato.Validar().Count > 0 || !codigo.StartsWith(formato.Prefijo, StringComparison.Ordinal))
            return null;

        if (!DigitoControlValido(codigo))
        {
            error = "La etiqueta de la balanza se leyó mal (dígito de control). Pásela otra vez.";
            return null;
        }

        var inicioCodigo = formato.Prefijo.Length;
        var inicioPeso = FormatoBalanza.LargoEan13 - 1 - formato.DigitosPeso;
        var plu = Normalizar(codigo.Substring(inicioCodigo, formato.DigitosCodigo))!;
        var peso = decimal.Parse(codigo.Substring(inicioPeso, formato.DigitosPeso)) / Potencia10(formato.DecimalesPeso);

        if (peso <= 0)
        {
            error = "La etiqueta de la balanza tiene peso cero. Vuelva a pesar el producto.";
            return null;
        }
        return new LecturaBalanza(plu, peso);
    }

    /// <summary>
    /// Deja el código de balanza (PLU) sin ceros a la izquierda, para que "00001", "0001" y "1" sean el mismo.
    /// Null si está vacío.
    /// </summary>
    public static string? Normalizar(string? codigo)
    {
        var limpio = codigo?.Trim() ?? "";
        if (limpio.Length == 0)
            return null;
        var sinCeros = limpio.TrimStart('0');
        return sinCeros.Length == 0 ? "0" : sinCeros;
    }

    /// <summary>Error para mostrar si el código de balanza de un producto no es válido (null si está bien o vacío).</summary>
    public static string? Revisar(string? codigo)
    {
        var limpio = codigo?.Trim() ?? "";
        if (limpio.Length == 0)
            return null;
        if (!limpio.All(char.IsAsciiDigit))
            return "El código de balanza solo puede tener números.";
        if (Normalizar(limpio)!.Length > MaximoLargo)
            return $"El código de balanza puede tener máximo {MaximoLargo} dígitos.";
        if (Normalizar(limpio) == "0")
            return "El código de balanza no puede ser 0.";
        return null;
    }

    /// <summary>Dígito de control EAN-13: pesos 1 y 3 alternados sobre los 12 primeros dígitos.</summary>
    public static bool DigitoControlValido(string ean13)
    {
        var suma = 0;
        for (var i = 0; i < 12; i++)
            suma += (ean13[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (10 - suma % 10) % 10 == ean13[12] - '0';
    }

    private static decimal Potencia10(int n)
    {
        var r = 1m;
        for (var i = 0; i < n; i++)
            r *= 10;
        return r;
    }
}
