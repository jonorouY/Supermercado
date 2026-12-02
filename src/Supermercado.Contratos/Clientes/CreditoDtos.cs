using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Clientes;

/// <summary>
/// La cuenta de fiado de un cliente: cuánto debe, hasta cuánto se le fía y lo que ha pasado
/// (fiados y abonos), del más reciente al más antiguo.
/// </summary>
/// <param name="Saldo">Lo que debe hoy. Negativo si abonó de más (quedó a su favor por una venta anulada).</param>
/// <param name="Cupo">Hasta cuánto se le fía sin clave de administrador.</param>
public sealed record EstadoCreditoDto(
    int ClienteId,
    string Nombre,
    decimal Saldo,
    decimal Cupo,
    IReadOnlyList<MovimientoCreditoDto> Movimientos)
{
    /// <summary>Cuánto más se le puede fiar sin pedir clave (0 si ya llegó al cupo).</summary>
    public decimal Disponible => Math.Max(0, Cupo - Saldo);
}

/// <summary>Un fiado (una venta a crédito) o un abono en la cuenta de un cliente.</summary>
/// <param name="Valor">Positivo: lo que se fió. Negativo: lo que abonó.</param>
/// <param name="VentaId">La venta, si es un fiado.</param>
/// <param name="MetodoPago">Con qué abonó, si es un abono.</param>
/// <param name="Anulada">Fiado de una venta que después se anuló: ya no suma al saldo.</param>
public sealed record MovimientoCreditoDto(
    DateTimeOffset FechaHora,
    decimal Valor,
    long? VentaId,
    MetodoPago? MetodoPago,
    string? Usuario,
    string? Nota,
    bool Anulada = false)
{
    public bool EsAbono => Valor < 0;
}

/// <summary>
/// El cliente paga parte (o todo) lo que debe. Entra en el turno abierto del cajero: si es en efectivo,
/// suma a la caja en el cierre.
/// </summary>
public sealed record RegistrarAbonoDto(decimal Valor, MetodoPago MetodoPago, int NumeroCaja, string? Nota = null)
{
    public const int MaximoNota = 200;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (Valor <= 0 || Valor > GuardarClienteDto.MaximoCupo)
            errores[nameof(Valor)] = ["Escriba cuánto abona el cliente (mayor que cero)."];
        else if (Valor != Math.Round(Valor, 0))
            errores[nameof(Valor)] = ["El abono va en pesos, sin centavos."];
        if (!MetodosPago.ParaAbonos.Contains(MetodoPago))
            errores[nameof(MetodoPago)] = ["El abono se recibe en efectivo, tarjeta, Nequi o transferencia."];
        if (NumeroCaja <= 0)
            errores[nameof(NumeroCaja)] = ["Número de caja no válido."];
        if (Nota?.Trim().Length > MaximoNota)
            errores[nameof(Nota)] = [$"La nota puede tener máximo {MaximoNota} caracteres."];
        return errores;
    }
}
