namespace Supermercado.Licencias;

/// <summary>
/// Formato del archivo "licencia.lic".
/// <see cref="Contenido"/> es el JSON de <see cref="DatosLicencia"/> en Base64, y
/// <see cref="Firma"/> es la firma digital de esos mismos bytes. Si alguien cambia
/// una sola letra del contenido, la firma deja de coincidir y la licencia se rechaza.
/// </summary>
public sealed record ArchivoLicencia(int Version, string Contenido, string Firma);
