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

    public DateTimeOffset ActualizadoEl { get; set; }
}
