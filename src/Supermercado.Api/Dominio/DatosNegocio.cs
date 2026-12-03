namespace Supermercado.Api.Dominio;

/// <summary>
/// Datos del negocio para el tiquete (nombre, NIT, dirección...). Hay una sola fila (Id = 1).
/// Se guarda en la tabla "datos_negocio".
/// </summary>
public class DatosNegocio
{
    public const int IdUnico = 1;

    public int Id { get; set; } = IdUnico;

    public string Nombre { get; set; } = "";

    public string? RazonSocial { get; set; }

    public string? Nit { get; set; }

    public string? Direccion { get; set; }

    public string? Ciudad { get; set; }

    public string? Telefono { get; set; }

    public string? Encabezado { get; set; }

    public string? MensajePie { get; set; }

    /// <summary>Máximo descuento (% por producto) que un cajero da sin autorización de un administrador.</summary>
    public decimal DescuentoMaximoCajero { get; set; } = Contratos.Negocio.DatosNegocioDto.DescuentoMaximoPorDefecto;

    // Formato de las etiquetas de la balanza (ver Contratos.Productos.FormatoBalanza).
    public string BalanzaPrefijo { get; set; } = "2";
    public int BalanzaDigitosCodigo { get; set; } = 5;
    public int BalanzaDigitosPeso { get; set; } = 5;
    public int BalanzaDecimalesPeso { get; set; } = 3;

    /// <summary>False si el negocio no es responsable de IVA: las ventas se guardan sin IVA (ver DatosNegocioDto.CobraIva).</summary>
    public bool CobraIva { get; set; } = true;

    public DateTimeOffset ActualizadoEl { get; set; }
}
