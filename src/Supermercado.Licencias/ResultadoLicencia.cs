using Supermercado.Contratos.Licencias;

namespace Supermercado.Licencias;

/// <summary>Resultado de revisar un archivo de licencia.</summary>
public sealed record ResultadoLicencia(bool Valida, DatosLicencia? Datos, string Mensaje, DateTimeOffset? VencePruebaUtc = null)
{
    /// <summary>Módulos que se pueden usar: los de la licencia si es válida, o los básicos si no.</summary>
    public IReadOnlyList<Modulo> ModulosActivos => Valida && Datos is not null ? Datos.Modulos : Planes.SinLicencia;

    public int MaxCajas => Valida && Datos is not null ? Math.Max(1, Datos.MaxCajas) : 1;

    public string Plan => Valida && Datos is not null ? Datos.Plan : "Sin licencia";

    public bool Permite(Modulo modulo) => ModulosActivos.Contains(modulo);

    public EstadoLicenciaDto ADto() =>
        new(Valida, Plan, Datos?.Cliente, Datos?.VenceEl, MaxCajas, ModulosActivos, Mensaje,
            VencePruebaUtc);

    public static ResultadoLicencia Invalida(string mensaje) => new(false, null, mensaje);
}
