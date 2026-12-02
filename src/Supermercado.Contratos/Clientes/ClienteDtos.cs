using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Clientes;

/// <summary>
/// Tipo de documento del cliente (los que pide la factura electrónica DIAN).
/// IMPORTANTE: no cambie el nombre de uno que ya exista, porque se guarda como texto en la base de datos.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TipoDocumento>))]
public enum TipoDocumento
{
    CedulaCiudadania,
    Nit,
    CedulaExtranjeria,
    Pasaporte,
}

public static class TiposDocumento
{
    /// <summary>Sigla corta para el tiquete y las listas: CC, NIT, CE, PP.</summary>
    public static string Sigla(this TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.CedulaCiudadania => "CC",
        TipoDocumento.Nit => "NIT",
        TipoDocumento.CedulaExtranjeria => "CE",
        TipoDocumento.Pasaporte => "PP",
        _ => tipo.ToString(),
    };

    public static string Nombre(this TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.CedulaCiudadania => "Cédula de ciudadanía",
        TipoDocumento.Nit => "NIT",
        TipoDocumento.CedulaExtranjeria => "Cédula de extranjería",
        TipoDocumento.Pasaporte => "Pasaporte",
        _ => tipo.ToString(),
    };
}

/// <summary>Un cliente, tal como lo devuelve el servidor.</summary>
public sealed record ClienteDto(
    int Id,
    TipoDocumento TipoDocumento,
    string NumeroDocumento,
    string Nombre,
    string? Telefono = null,
    string? Correo = null,
    string? Direccion = null,
    decimal CupoCredito = 0,
    decimal Saldo = 0)
{
    /// <summary>"CC 1020304" para listas y tiquete.</summary>
    public string Documento => $"{TipoDocumento.Sigla()} {NumeroDocumento}";
}

/// <summary>Datos para crear o modificar un cliente.</summary>
/// <param name="CupoCredito">
/// Hasta cuánto se le puede fiar sin clave de administrador (0: cada fiado la pide). Null: no se cambia
/// (al crear, queda en 0). Solo un administrador lo puede cambiar.
/// </param>
public sealed record GuardarClienteDto(
    TipoDocumento TipoDocumento,
    string NumeroDocumento,
    string Nombre,
    string? Telefono = null,
    string? Correo = null,
    string? Direccion = null,
    decimal? CupoCredito = null)
{
    public const int MaximoNombre = 150;
    public const int MaximoDocumento = 20;
    public const decimal MaximoCupo = 100_000_000m;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (!Enum.IsDefined(TipoDocumento))
            errores[nameof(TipoDocumento)] = ["Tipo de documento no válido."];

        var numero = LimpiarDocumento(NumeroDocumento);
        if (numero.Length == 0)
            errores[nameof(NumeroDocumento)] = ["Escriba el número de documento."];
        else if (numero.Length > MaximoDocumento)
            errores[nameof(NumeroDocumento)] = [$"El documento puede tener máximo {MaximoDocumento} caracteres."];
        else if (TipoDocumento != TipoDocumento.Pasaporte && !numero.All(c => char.IsAsciiDigit(c) || c == '-'))
            errores[nameof(NumeroDocumento)] = ["El documento solo puede tener números (y el guion del dígito de verificación del NIT)."];

        if (string.IsNullOrWhiteSpace(Nombre))
            errores[nameof(Nombre)] = ["Escriba el nombre del cliente."];
        else if (Nombre.Trim().Length > MaximoNombre)
            errores[nameof(Nombre)] = [$"El nombre puede tener máximo {MaximoNombre} caracteres."];

        if (Telefono?.Trim().Length > 30)
            errores[nameof(Telefono)] = ["El teléfono puede tener máximo 30 caracteres."];
        if (Correo?.Trim() is { Length: > 0 } correo && (correo.Length > 150 || !correo.Contains('@') || correo.Contains(' ')))
            errores[nameof(Correo)] = ["El correo no es válido (ejemplo: nombre@correo.com)."];
        if (Direccion?.Trim().Length > 200)
            errores[nameof(Direccion)] = ["La dirección puede tener máximo 200 caracteres."];
        if (CupoCredito is < 0 or > MaximoCupo)
            errores[nameof(CupoCredito)] = [$"El cupo de crédito debe estar entre 0 y {MaximoCupo:N0}."];

        return errores;
    }

    /// <summary>El número sin espacios ni puntos: "1.020.304" → "1020304"; "900.123.456-7" → "900123456-7".</summary>
    public static string LimpiarDocumento(string? numero) =>
        new((numero ?? "").Where(c => !char.IsWhiteSpace(c) && c != '.' && c != ',').ToArray());

    /// <summary>Los mismos datos sin espacios sobrantes y con null en lo que quedó vacío.</summary>
    public GuardarClienteDto Limpio() => new(
        TipoDocumento,
        LimpiarDocumento(NumeroDocumento).ToUpperInvariant(),
        string.Join(' ', (Nombre ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)),
        Vacio(Telefono),
        Vacio(Correo)?.ToLowerInvariant(),
        Vacio(Direccion),
        CupoCredito is { } cupo ? Math.Round(cupo, 0) : null);

    private static string? Vacio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}

/// <summary>El cliente de una venta, como quedó guardado (para el tiquete y la factura).</summary>
public sealed record ClienteVentaDto(int Id, TipoDocumento TipoDocumento, string NumeroDocumento, string Nombre)
{
    public string Documento => $"{TipoDocumento.Sigla()} {NumeroDocumento}";
}
