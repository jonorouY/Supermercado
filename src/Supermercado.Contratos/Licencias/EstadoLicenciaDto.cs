namespace Supermercado.Contratos.Licencias;

/// <summary>Lo que el servidor informa a las cajas sobre la licencia instalada.</summary>
public sealed record EstadoLicenciaDto(
    bool Valida,
    string Plan,
    string? Cliente,
    DateOnly? VenceEl,
    int MaxCajas,
    IReadOnlyList<Modulo> Modulos,
    string Mensaje,
    DateTimeOffset? VencePruebaUtc = null);
