using Supermercado.Contratos.Licencias;

namespace Supermercado.Licencias;

/// <summary>Información que va dentro de una licencia. Esto es lo que se firma.</summary>
public sealed record DatosLicencia
{
    /// <summary>Nombre del supermercado o cliente.</summary>
    public required string Cliente { get; init; }

    /// <summary>NIT o cédula del cliente (opcional).</summary>
    public string? Nit { get; init; }

    /// <summary>Nombre del plan vendido (Basico, Estandar, Premium...).</summary>
    public required string Plan { get; init; }

    /// <summary>Módulos que quedan activos con esta licencia.</summary>
    public required IReadOnlyList<Modulo> Modulos { get; init; }

    /// <summary>Cantidad máxima de cajas (PCs) que pueden conectarse al servidor.</summary>
    public int MaxCajas { get; init; } = 1;

    public required DateOnly EmitidaEl { get; init; }

    /// <summary>Fecha de vencimiento. Null = licencia sin vencimiento.</summary>
    public DateOnly? VenceEl { get; init; }

    /// <summary>
    /// Reservado para el futuro: identificador del PC servidor, para que la licencia
    /// solo funcione en ese equipo. Por ahora no se valida.
    /// </summary>
    public string? IdEquipo { get; init; }
}
