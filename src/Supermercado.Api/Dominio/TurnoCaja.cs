namespace Supermercado.Api.Dominio;

/// <summary>
/// Turno de caja: un cajero abre la caja con una base de dinero, vende, y al final cuenta el dinero
/// y cierra. Se guarda en la tabla "turnos_caja". En cada caja puede haber solo un turno abierto,
/// y cada usuario puede tener solo un turno abierto.
/// </summary>
public class TurnoCaja
{
    public long Id { get; set; }

    public int NumeroCaja { get; set; }

    /// <summary>Cajero dueño del turno.</summary>
    public int UsuarioId { get; set; }

    public Usuario? Usuario { get; set; }

    public DateTimeOffset AbiertoEl { get; set; }

    /// <summary>Dinero con el que empezó la caja (para dar cambio).</summary>
    public decimal BaseInicial { get; set; }

    // ── Lo siguiente se llena al cerrar ──

    public DateTimeOffset? CerradoEl { get; set; }

    /// <summary>Quién cerró (el mismo cajero, o un administrador).</summary>
    public int? CerradoPorId { get; set; }

    public Usuario? CerradoPor { get; set; }

    public int CantidadVentas { get; set; }

    public decimal TotalVentas { get; set; }

    public decimal TotalIva { get; set; }

    public decimal VentasEfectivo { get; set; }

    public decimal? EfectivoEsperado { get; set; }

    public decimal? EfectivoContado { get; set; }

    /// <summary>Contado − esperado. Positivo: sobró. Negativo: faltó.</summary>
    public decimal? Diferencia { get; set; }

    public string? Observaciones { get; set; }

    /// <summary>Ventas anuladas en el turno (no cuentan en los totales). Se llena al cerrar.</summary>
    public int CantidadAnuladas { get; set; }

    public decimal TotalAnulado { get; set; }

    /// <summary>Retiros, gastos e ingresos de caja del turno. Se llenan al cerrar.</summary>
    public decimal TotalIngresos { get; set; }

    public decimal TotalRetiros { get; set; }

    public decimal TotalGastos { get; set; }

    /// <summary>Abonos de clientes a lo que deben, recibidos en el turno (todos los medios).</summary>
    public decimal TotalAbonos { get; set; }

    /// <summary>La parte de los abonos que se recibió en efectivo: suma al efectivo esperado.</summary>
    public decimal AbonosEfectivo { get; set; }
}
