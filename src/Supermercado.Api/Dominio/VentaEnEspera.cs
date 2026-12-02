namespace Supermercado.Api.Dominio;

/// <summary>
/// Una venta que el cajero dejó en espera para atender a otro cliente (tabla "ventas_en_espera").
/// Se borra cuando alguien la retoma o la descarta.
/// </summary>
public class VentaEnEspera
{
    public long Id { get; set; }

    /// <summary>Caja donde se dejó (se puede retomar desde cualquier caja).</summary>
    public int NumeroCaja { get; set; }

    public int UsuarioId { get; set; }

    public Usuario? Usuario { get; set; }

    public string? Nota { get; set; }

    /// <summary>El cliente de la venta, si tenía. Si el cliente se elimina, la venta en espera queda sin cliente.</summary>
    public int? ClienteId { get; set; }

    public DateTimeOffset CreadaEl { get; set; }

    /// <summary>Los productos (id, cantidad y descuento) en JSON. Los precios se leen al retomarla.</summary>
    public string Lineas { get; set; } = "[]";
}
