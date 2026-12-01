namespace Supermercado.Api.Respaldos;

/// <summary>
/// Configuración de las copias de seguridad (sección "Respaldos" de appsettings.json o appsettings.Local.json).
/// </summary>
public sealed class OpcionesRespaldo
{
    public const string Seccion = "Respaldos";

    /// <summary>Carpeta de las copias. Vacío: C:\ProgramData\SupermercadoPOS\Copias.</summary>
    public string? Carpeta { get; set; }

    /// <summary>Otra carpeta donde también se copia cada respaldo (USB, OneDrive, Google Drive...). Opcional.</summary>
    public string? CarpetaExtra { get; set; }

    /// <summary>Hora de la copia automática de cada día (hora del PC servidor), por ejemplo "22:00".</summary>
    public string HoraDiaria { get; set; } = "22:00";

    /// <summary>Cuántas copias se guardan; las más viejas se borran.</summary>
    public int Conservar { get; set; } = 30;

    /// <summary>Si es false, solo se sacan copias a mano (F10). Las pruebas lo apagan.</summary>
    public bool Automatico { get; set; } = true;

    /// <summary>Ruta de pg_dump.exe. Vacío: se busca en la instalación de PostgreSQL.</summary>
    public string? RutaPgDump { get; set; }

    /// <summary>
    /// Archivo donde se guarda lo que el administrador cambia desde F10 (tiene prioridad sobre appsettings).
    /// Vacío: C:\ProgramData\SupermercadoPOS\respaldos.json.
    /// </summary>
    public string? ArchivoConfiguracion { get; set; }

    public string ArchivoConfiguracionFinal => string.IsNullOrWhiteSpace(ArchivoConfiguracion)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupermercadoPOS", "respaldos.json")
        : ArchivoConfiguracion;

    public OpcionesRespaldo Copiar() => (OpcionesRespaldo)MemberwiseClone();

    public string CarpetaFinal => string.IsNullOrWhiteSpace(Carpeta)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupermercadoPOS", "Copias")
        : Carpeta;

    public TimeOnly Hora => TimeOnly.TryParse(HoraDiaria, out var hora) ? hora : new TimeOnly(22, 0);
}
