using System.Text.Json.Serialization;

namespace Supermercado.Contratos.Turnos;

/// <summary>
/// Dinero que entra o sale de la caja sin ser una venta. Viaja y se guarda como texto ("Retiro"...):
/// no cambie el nombre de uno que ya exista.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TipoMovimientoCaja>))]
public enum TipoMovimientoCaja
{
    /// <summary>Se saca dinero para guardarlo (caja fuerte, consignar). Resta del efectivo esperado.</summary>
    Retiro,

    /// <summary>Se paga algo con dinero de la caja (proveedor, domicilio, aseo). Resta.</summary>
    Gasto,

    /// <summary>Se mete dinero a la caja (más sencillo para dar cambio). Suma.</summary>
    Ingreso,
}

public static class TiposMovimientoCaja
{
    public static string Nombre(this TipoMovimientoCaja tipo) => tipo switch
    {
        TipoMovimientoCaja.Retiro => "Retiro",
        TipoMovimientoCaja.Gasto => "Gasto",
        TipoMovimientoCaja.Ingreso => "Ingreso",
        _ => tipo.ToString(),
    };

    /// <summary>+1 si el dinero entra a la caja, −1 si sale.</summary>
    public static int Signo(this TipoMovimientoCaja tipo) => tipo == TipoMovimientoCaja.Ingreso ? 1 : -1;
}

/// <summary>Registrar un retiro, gasto o ingreso en el turno abierto.</summary>
public sealed record RegistrarMovimientoCajaDto(TipoMovimientoCaja Tipo, decimal Valor, string Concepto)
{
    public const int MaximoConcepto = 200;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (!Enum.IsDefined(Tipo))
            errores[nameof(Tipo)] = ["Escoja si es retiro, gasto o ingreso."];

        if (Valor <= 0)
            errores[nameof(Valor)] = ["El valor debe ser mayor que cero."];
        else if (Valor > AbrirTurnoDto.MaximoDinero)
            errores[nameof(Valor)] = [$"El valor no puede pasar de {AbrirTurnoDto.MaximoDinero:N0}."];
        else if (decimal.Round(Valor, 2) != Valor)
            errores[nameof(Valor)] = ["El valor puede tener máximo 2 decimales."];

        var concepto = Concepto?.Trim() ?? "";
        if (concepto.Length < 3)
            errores[nameof(Concepto)] = ["Escriba el concepto (por ejemplo: pago a Postobón, factura 123)."];
        else if (concepto.Length > MaximoConcepto)
            errores[nameof(Concepto)] = [$"El concepto no puede tener más de {MaximoConcepto} caracteres."];

        return errores;
    }
}

/// <summary>Un retiro, gasto o ingreso registrado.</summary>
public sealed record MovimientoCajaDto(
    long Id,
    long TurnoId,
    TipoMovimientoCaja Tipo,
    decimal Valor,
    string Concepto,
    string RegistradoPor,
    DateTimeOffset FechaHora);
