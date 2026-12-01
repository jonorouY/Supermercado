using Supermercado.Contratos.Turnos;

namespace Supermercado.Api.Dominio;

/// <summary>
/// Retiro, gasto o ingreso de dinero en un turno de caja (no es una venta). Entra en el cuadre del cierre.
/// Se guarda en la tabla "movimientos_caja".
/// </summary>
public class MovimientoCaja
{
    public long Id { get; set; }

    public long TurnoId { get; set; }

    public TipoMovimientoCaja Tipo { get; set; }

    /// <summary>Siempre positivo; el tipo dice si suma o resta.</summary>
    public decimal Valor { get; set; }

    public string Concepto { get; set; } = "";

    /// <summary>El administrador que lo autorizó.</summary>
    public int UsuarioId { get; set; }

    public Usuario? Usuario { get; set; }

    public DateTimeOffset FechaHora { get; set; }
}
