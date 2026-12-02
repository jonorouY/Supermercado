using Supermercado.Contratos.Ventas;

namespace Supermercado.Api.Dominio;

/// <summary>
/// Un pago de un cliente a lo que debe por fiado (tabla "abonos_credito"). Lo que debe un cliente es la suma de lo
/// fiado en ventas no anuladas menos sus abonos. Entra en el turno del cajero que lo recibió: el efectivo suma a la caja.
/// </summary>
public class AbonoCredito
{
    public long Id { get; set; }

    public int ClienteId { get; set; }

    public decimal Valor { get; set; }

    /// <summary>Con qué pagó: efectivo, tarjeta, Nequi o transferencia (nunca crédito).</summary>
    public MetodoPago MetodoPago { get; set; }

    public string? Nota { get; set; }

    /// <summary>Turno en el que se recibió (para el cierre de caja).</summary>
    public long TurnoId { get; set; }

    /// <summary>El cajero que lo recibió.</summary>
    public int UsuarioId { get; set; }

    public Usuario? Usuario { get; set; }

    public DateTimeOffset FechaHora { get; set; }
}
