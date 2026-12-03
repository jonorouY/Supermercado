namespace Supermercado.Contratos.Respaldos;

/// <summary>Resultado de sacar una copia de seguridad de la base de datos.</summary>
/// <param name="Archivo">Nombre del archivo creado (null si falló).</param>
/// <param name="Aviso">Algo salió a medias: por ejemplo, no se pudo copiar a la carpeta extra (USB, nube).</param>
public sealed record ResultadoRespaldoDto(
    bool Exito,
    DateTimeOffset FechaHora,
    string? Archivo,
    long TamanoBytes,
    string Mensaje,
    string? Aviso = null);

/// <summary>
/// Lo que el administrador puede cambiar desde F10. Las carpetas son del PC donde corre el servidor.
/// </summary>
/// <param name="Carpeta">Vacío: la carpeta por defecto (C:\ProgramData\SupermercadoPOS\Copias).</param>
/// <param name="CarpetaExtra">Vacío: no se copia a otra parte.</param>
public sealed record ConfiguracionRespaldosDto(string? Carpeta, string? CarpetaExtra, string HoraDiaria, int Conservar)
{
    public const int MaximoConservar = 365;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (!TimeOnly.TryParseExact(HoraDiaria?.Trim(), ["H:mm", "HH:mm"], out _))
            errores[nameof(HoraDiaria)] = ["Escriba la hora en formato 24 horas, por ejemplo 22:00 o 21:30."];

        if (Conservar is < 1 or > MaximoConservar)
            errores[nameof(Conservar)] = [$"Se pueden guardar entre 1 y {MaximoConservar} copias."];

        foreach (var (campo, ruta) in new[] { (nameof(Carpeta), Carpeta), (nameof(CarpetaExtra), CarpetaExtra) })
        {
            if (string.IsNullOrWhiteSpace(ruta))
                continue;
            if (!Path.IsPathFullyQualified(ruta.Trim()))
                errores[campo] = ["Escriba la ruta completa, por ejemplo D:\\CopiasSupermercado."];
        }

        if (!string.IsNullOrWhiteSpace(Carpeta) && !string.IsNullOrWhiteSpace(CarpetaExtra)
            && string.Equals(Path.GetFullPath(Carpeta.Trim()).TrimEnd('\\'), Path.GetFullPath(CarpetaExtra.Trim()).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase))
            errores.TryAdd(nameof(CarpetaExtra), ["La carpeta extra debe ser distinta de la principal."]);

        return errores;
    }
}

/// <summary>Una copia guardada en la carpeta de copias.</summary>
public sealed record CopiaDto(string Nombre, DateTimeOffset FechaHora, long TamanoBytes);

/// <summary>Cómo están las copias de seguridad (lo ve el administrador en F10).</summary>
/// <param name="PgDump">Ruta de pg_dump.exe, o null si no se encontró (sin él no se pueden sacar copias).</param>
/// <param name="HoraDiaria">Hora de la copia automática, por ejemplo "22:00".</param>
public sealed record EstadoRespaldosDto(
    string Carpeta,
    string? CarpetaExtra,
    string HoraDiaria,
    int Conservar,
    bool Automatico,
    string? PgDump,
    ResultadoRespaldoDto? Ultimo,
    IReadOnlyList<CopiaDto> Copias);

/// <summary>
/// Volver la base de datos a como estaba en una copia (F10 → Copias de seguridad). Antes de restaurar, el servidor
/// saca una copia de cómo está todo ahora, por si se escogió la copia equivocada.
/// </summary>
/// <param name="Nombre">El nombre del archivo, tal como sale en la lista de copias.</param>
public sealed record RestaurarCopiaDto(string Nombre);
