namespace Supermercado.Contratos.Licencias;

public sealed record EquipoLicenciaDto(string IdEquipo)
{
    public static bool EsValido(string? valor) =>
        valor is { Length: 64 } && valor.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

public sealed record ArchivoLicenciaDto(string Contenido);
