using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;
using Npgsql;
using Supermercado.Contratos.Respaldos;

namespace Supermercado.Api.Respaldos;

/// <summary>
/// Saca copias de seguridad de la base de datos con pg_dump (la herramienta oficial de PostgreSQL),
/// guarda las últimas N y, si se configuró, también las copia a otra carpeta (USB, nube).
/// Una sola copia a la vez.
/// </summary>
public sealed class ServicioRespaldo
{
    public const string Prefijo = "supermercado_";
    public const string Extension = ".backup";
    private const string FormatoFecha = "yyyyMMdd_HHmmss";
    private static readonly TimeSpan TiempoMaximo = TimeSpan.FromMinutes(15);

    private readonly SemaphoreSlim _unaALaVez = new(1, 1);
    private readonly IConfiguration configuracion;
    private readonly TimeProvider reloj;
    private readonly ILogger<ServicioRespaldo> log;
    private OpcionesRespaldo _opciones;

    public ServicioRespaldo(IOptions<OpcionesRespaldo> opciones, IConfiguration configuracion, TimeProvider reloj,
        ILogger<ServicioRespaldo> log)
    {
        this.configuracion = configuracion;
        this.reloj = reloj;
        this.log = log;
        _opciones = AplicarArchivo(opciones.Value.Copiar(), log);
    }

    public OpcionesRespaldo Opciones => _opciones;

    /// <summary>Avisa a la copia automática que cambió la hora (para no esperar hasta la hora vieja).</summary>
    public event Action? ConfiguracionCambiada;

    /// <summary>Lo que el administrador cambió en F10 tiene prioridad sobre appsettings.</summary>
    private static OpcionesRespaldo AplicarArchivo(OpcionesRespaldo opciones, ILogger log)
    {
        var archivo = opciones.ArchivoConfiguracionFinal;
        if (!File.Exists(archivo))
            return opciones;
        try
        {
            var guardada = System.Text.Json.JsonSerializer.Deserialize<ConfiguracionRespaldosDto>(File.ReadAllText(archivo));
            if (guardada is not null && guardada.Validar().Count == 0)
                return Aplicar(opciones, guardada);
            log.LogWarning("La configuración de copias en {Archivo} no es válida; se usa la de appsettings.", archivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            log.LogWarning(ex, "No se pudo leer {Archivo}; se usa la configuración de appsettings.", archivo);
        }
        return opciones;
    }

    private static OpcionesRespaldo Aplicar(OpcionesRespaldo opciones, ConfiguracionRespaldosDto datos)
    {
        var nuevas = opciones.Copiar();
        nuevas.Carpeta = string.IsNullOrWhiteSpace(datos.Carpeta) ? null : datos.Carpeta.Trim();
        nuevas.CarpetaExtra = string.IsNullOrWhiteSpace(datos.CarpetaExtra) ? null : datos.CarpetaExtra.Trim();
        nuevas.HoraDiaria = TimeOnly.ParseExact(datos.HoraDiaria.Trim(), ["H:mm", "HH:mm"]).ToString("HH:mm", CultureInfo.InvariantCulture);
        nuevas.Conservar = datos.Conservar;
        return nuevas;
    }

    /// <summary>
    /// Guarda lo que cambió el administrador. Devuelve los errores por campo (vacío si se guardó).
    /// La carpeta principal debe poder crearse; la extra puede no estar disponible (USB desconectada).
    /// </summary>
    public Dictionary<string, string[]> GuardarConfiguracion(ConfiguracionRespaldosDto datos)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return errores;

        var nuevas = Aplicar(_opciones, datos);
        try
        {
            Directory.CreateDirectory(nuevas.CarpetaFinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new() { [nameof(datos.Carpeta)] = [$"No se pudo usar la carpeta {nuevas.CarpetaFinal}: {ex.Message}"] };
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(nuevas.ArchivoConfiguracionFinal)!);
            File.WriteAllText(nuevas.ArchivoConfiguracionFinal, System.Text.Json.JsonSerializer.Serialize(
                new ConfiguracionRespaldosDto(nuevas.Carpeta, nuevas.CarpetaExtra, nuevas.HoraDiaria, nuevas.Conservar),
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new() { [""] = [$"No se pudo guardar la configuración: {ex.Message}"] };
        }

        _opciones = nuevas;
        log.LogInformation("Configuración de copias cambiada: carpeta {Carpeta}, extra {Extra}, hora {Hora}, conservar {Conservar}",
            nuevas.CarpetaFinal, nuevas.CarpetaExtra ?? "(ninguna)", nuevas.HoraDiaria, nuevas.Conservar);
        ConfiguracionCambiada?.Invoke();
        return [];
    }

    /// <summary>El resultado de la última copia que se intentó desde que arrancó el servidor.</summary>
    public ResultadoRespaldoDto? Ultimo { get; private set; }

    public EstadoRespaldosDto Estado() => new(
        Opciones.CarpetaFinal,
        string.IsNullOrWhiteSpace(Opciones.CarpetaExtra) ? null : Opciones.CarpetaExtra,
        Opciones.Hora.ToString("HH:mm", CultureInfo.InvariantCulture),
        Opciones.Conservar,
        Opciones.Automatico,
        BuscarPgDump(),
        Ultimo,
        ListarCopias());

    /// <summary>Copias en la carpeta, de la más nueva a la más vieja.</summary>
    public IReadOnlyList<CopiaDto> ListarCopias()
    {
        var carpeta = new DirectoryInfo(Opciones.CarpetaFinal);
        if (!carpeta.Exists)
            return [];

        return carpeta.EnumerateFiles(Prefijo + "*" + Extension)
            .Select(a => new CopiaDto(a.Name, FechaDelNombre(a.Name) ?? new DateTimeOffset(a.LastWriteTimeUtc, TimeSpan.Zero), a.Length))
            .OrderByDescending(c => c.FechaHora)
            .ToList();
    }

    public async Task<ResultadoRespaldoDto> HacerCopiaAsync(string motivo, CancellationToken ct)
    {
        await _unaALaVez.WaitAsync(ct);
        try
        {
            Ultimo = await SacarCopiaAsync(ct);
            if (Ultimo.Exito)
                log.LogInformation("Copia de seguridad ({Motivo}): {Archivo} ({Tamano:N0} bytes). {Aviso}",
                    motivo, Ultimo.Archivo, Ultimo.TamanoBytes, Ultimo.Aviso);
            else
                log.LogError("No se pudo sacar la copia de seguridad ({Motivo}): {Mensaje}", motivo, Ultimo.Mensaje);
            return Ultimo;
        }
        finally
        {
            _unaALaVez.Release();
        }
    }

    /// <summary>
    /// Vuelve la base de datos a como estaba en una copia. Antes saca una copia de cómo está todo ahora (si esa falla,
    /// no restaura nada). La restauración va en una sola transacción: si algo falla, la base queda como estaba.
    /// Las conexiones abiertas de las cajas se cierran; las cajas deben ingresar de nuevo.
    /// </summary>
    /// <returns>Si salió bien, en <c>Archivo</c> va el nombre de la copia que se sacó antes de restaurar.</returns>
    public async Task<ResultadoRespaldoDto> RestaurarAsync(string nombre, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        if (string.IsNullOrWhiteSpace(nombre) || ListarCopias().All(c => c.Nombre != nombre))
            return Fallo(ahora, "Esa copia no está en la carpeta de copias. Actualice la lista y escójala otra vez.");

        var pgRestore = BuscarPgDump() is { } pgDump ? Path.Combine(Path.GetDirectoryName(pgDump)!, "pg_restore.exe") : null;
        if (pgRestore is null || !File.Exists(pgRestore))
            return Fallo(ahora, "No se encontró pg_restore.exe (viene con PostgreSQL, junto a pg_dump.exe).");

        var cadena = configuracion.GetConnectionString("Pos");
        if (string.IsNullOrWhiteSpace(cadena))
            return Fallo(ahora, "Falta la conexión a la base de datos (ConnectionStrings:Pos).");
        var conexion = new NpgsqlConnectionStringBuilder(cadena);

        await _unaALaVez.WaitAsync(ct);
        // Se trabaja sobre una copia temporal del archivo: la copia "de antes" podría borrar la escogida si era la más vieja.
        var temporal = Path.Combine(Path.GetTempPath(), "restaurar_" + Guid.NewGuid().ToString("N") + Extension);
        try
        {
            File.Copy(Path.Combine(Opciones.CarpetaFinal, nombre), temporal);

            var antes = await SacarCopiaAsync(ct);
            Ultimo = antes;
            if (!antes.Exito)
                return Fallo(ahora, "No se restauró nada: antes hay que guardar una copia de cómo está todo ahora, y esa copia falló. " +
                                    antes.Mensaje);

            // Nadie más puede estar usando la base mientras se reemplazan las tablas.
            NpgsqlConnection.ClearAllPools();
            await using (var db = new NpgsqlConnection(cadena))
            {
                await db.OpenAsync(ct);
                await using var cerrar = new NpgsqlCommand(
                    "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()", db);
                await cerrar.ExecuteNonQueryAsync(ct);
            }

            var (codigo, errores) = await EjecutarAsync(pgRestore, conexion.Password,
            [
                "--host", conexion.Host ?? "localhost",
                "--port", conexion.Port.ToString(CultureInfo.InvariantCulture),
                "--username", conexion.Username ?? "postgres",
                "--no-password",
                "--dbname", conexion.Database ?? "supermercado_pos",
                "--clean", "--if-exists", "--no-owner", "--no-privileges",
                "--single-transaction", "--exit-on-error",
                temporal,
            ], ct);
            NpgsqlConnection.ClearAllPools();

            if (codigo != 0)
            {
                log.LogError("No se pudo restaurar {Copia}: {Errores}", nombre, errores);
                return Fallo(ahora, "No se pudo restaurar (la base de datos quedó como estaba): " + errores.Trim());
            }

            log.LogWarning("Base de datos restaurada desde {Copia}. Copia de antes de restaurar: {Antes}", nombre, antes.Archivo);
            return new ResultadoRespaldoDto(true, ahora, antes.Archivo, antes.TamanoBytes,
                $"Se restauró la copia {nombre}. Lo que había antes quedó guardado en {antes.Archivo}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NpgsqlException
                                       or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.LogError(ex, "No se pudo restaurar {Copia}", nombre);
            return Fallo(ahora, "No se pudo restaurar: " + ex.Message);
        }
        finally
        {
            BorrarSinError(temporal);
            _unaALaVez.Release();
        }
    }

    /// <summary>Corre una herramienta de PostgreSQL con su límite de tiempo. La contraseña va por variable de entorno.</summary>
    private static async Task<(int Codigo, string Errores)> EjecutarAsync(string programa, string? clave,
        IEnumerable<string> argumentos, CancellationToken ct)
    {
        var inicio = new ProcessStartInfo(programa)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argumento in argumentos)
            inicio.ArgumentList.Add(argumento);
        if (!string.IsNullOrEmpty(clave))
            inicio.Environment["PGPASSWORD"] = clave;

        using var proceso = Process.Start(inicio)!;
        var errores = proceso.StandardError.ReadToEndAsync(ct);
        _ = proceso.StandardOutput.ReadToEndAsync(ct);
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TiempoMaximo);
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            proceso.Kill(entireProcessTree: true);
            return (-1, "Tardó demasiado y se canceló.");
        }
        return (proceso.ExitCode, await errores);
    }

    private async Task<ResultadoRespaldoDto> SacarCopiaAsync(CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var pgDump = BuscarPgDump();
        if (pgDump is null)
            return Fallo(ahora, "No se encontró pg_dump.exe (viene con PostgreSQL). Indique su ruta en " +
                                "appsettings.Local.json → Respaldos:RutaPgDump.");

        var cadena = configuracion.GetConnectionString("Pos");
        if (string.IsNullOrWhiteSpace(cadena))
            return Fallo(ahora, "Falta la conexión a la base de datos (ConnectionStrings:Pos).");
        var conexion = new NpgsqlConnectionStringBuilder(cadena);

        var carpeta = Opciones.CarpetaFinal;
        try
        {
            Directory.CreateDirectory(carpeta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fallo(ahora, $"No se pudo crear la carpeta {carpeta}: {ex.Message}");
        }

        var nombre = NombreArchivo(TimeZoneInfo.ConvertTime(ahora, reloj.LocalTimeZone).DateTime);
        var destino = Path.Combine(carpeta, nombre);
        var temporal = destino + ".tmp"; // si se corta a la mitad, no queda una copia dañada con el nombre bueno

        var inicio = new ProcessStartInfo(pgDump)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argumento in new[]
                 {
                     "--host", conexion.Host ?? "localhost",
                     "--port", conexion.Port.ToString(CultureInfo.InvariantCulture),
                     "--username", conexion.Username ?? "postgres",
                     "--format", "custom", // comprimido; se restaura con pg_restore
                     "--no-password",
                     "--file", temporal,
                     conexion.Database ?? "supermercado_pos",
                 })
            inicio.ArgumentList.Add(argumento);
        if (!string.IsNullOrEmpty(conexion.Password))
            inicio.Environment["PGPASSWORD"] = conexion.Password; // no va en la línea de comandos

        try
        {
            using var proceso = Process.Start(inicio)!;
            var errores = proceso.StandardError.ReadToEndAsync(ct);
            _ = proceso.StandardOutput.ReadToEndAsync(ct);

            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TiempoMaximo);
            try
            {
                await proceso.WaitForExitAsync(limite.Token);
            }
            catch (OperationCanceledException)
            {
                proceso.Kill(entireProcessTree: true);
                BorrarSinError(temporal);
                return Fallo(ahora, "La copia tardó demasiado y se canceló.");
            }

            if (proceso.ExitCode != 0)
            {
                BorrarSinError(temporal);
                return Fallo(ahora, "pg_dump falló: " + (await errores).Trim());
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            BorrarSinError(temporal);
            return Fallo(ahora, "No se pudo ejecutar pg_dump: " + ex.Message);
        }

        File.Move(temporal, destino, overwrite: true);
        var tamano = new FileInfo(destino).Length;

        var aviso = CopiarACarpetaExtra(destino);
        BorrarViejas(carpeta);
        if (!string.IsNullOrWhiteSpace(Opciones.CarpetaExtra) && aviso is null)
            BorrarViejas(Opciones.CarpetaExtra);

        return new ResultadoRespaldoDto(true, ahora, nombre, tamano, "Copia de seguridad guardada.", aviso);
    }

    /// <summary>Devuelve un aviso si no se pudo copiar a la carpeta extra (la copia principal sí quedó).</summary>
    private string? CopiarACarpetaExtra(string archivo)
    {
        if (string.IsNullOrWhiteSpace(Opciones.CarpetaExtra))
            return null;
        try
        {
            Directory.CreateDirectory(Opciones.CarpetaExtra);
            File.Copy(archivo, Path.Combine(Opciones.CarpetaExtra, Path.GetFileName(archivo)), overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"No se pudo copiar a {Opciones.CarpetaExtra} (¿está conectada la USB?): {ex.Message}";
        }
    }

    private void BorrarViejas(string carpeta)
    {
        try
        {
            var archivos = new DirectoryInfo(carpeta).EnumerateFiles(Prefijo + "*" + Extension).Select(a => a.Name);
            foreach (var nombre in CopiasParaBorrar(archivos, Opciones.Conservar))
                BorrarSinError(Path.Combine(carpeta, nombre));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudieron borrar las copias viejas de {Carpeta}", carpeta);
        }
    }

    /// <summary>pg_dump.exe: el configurado, o el de la versión más nueva de PostgreSQL instalada.</summary>
    public string? BuscarPgDump()
    {
        if (!string.IsNullOrWhiteSpace(Opciones.RutaPgDump))
            return File.Exists(Opciones.RutaPgDump) ? Opciones.RutaPgDump : null;

        foreach (var programas in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 }.Where(p => !string.IsNullOrEmpty(p)).Distinct())
        {
            var postgres = new DirectoryInfo(Path.Combine(programas, "PostgreSQL"));
            if (!postgres.Exists)
                continue;

            var encontrado = postgres.EnumerateDirectories()
                .Select(d => (Version: int.TryParse(d.Name.Split('.')[0], out var v) ? v : 0,
                              Ruta: Path.Combine(d.FullName, "bin", "pg_dump.exe")))
                .Where(x => File.Exists(x.Ruta))
                .OrderByDescending(x => x.Version)
                .Select(x => x.Ruta)
                .FirstOrDefault();
            if (encontrado is not null)
                return encontrado;
        }

        // En el PATH (por ejemplo, si PostgreSQL se instaló de otra forma).
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(c => Path.Combine(c.Trim(), "pg_dump.exe"))
            .FirstOrDefault(File.Exists);
    }

    // ───────────────────────────── Reglas (se prueban sin base de datos) ─────────────────────────────

    public static string NombreArchivo(DateTime horaLocal) =>
        Prefijo + horaLocal.ToString(FormatoFecha, CultureInfo.InvariantCulture) + Extension;

    public static DateTimeOffset? FechaDelNombre(string nombre)
    {
        if (!nombre.StartsWith(Prefijo, StringComparison.OrdinalIgnoreCase) || !nombre.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return null;
        var texto = nombre[Prefijo.Length..^Extension.Length];
        return DateTime.TryParseExact(texto, FormatoFecha, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var fecha)
            ? new DateTimeOffset(fecha)
            : null;
    }

    /// <summary>Las copias que sobran: todas menos las <paramref name="conservar"/> más nuevas (mínimo 1).</summary>
    public static IEnumerable<string> CopiasParaBorrar(IEnumerable<string> nombres, int conservar) =>
        nombres
            .Select(n => (Nombre: n, Fecha: FechaDelNombre(n)))
            .Where(x => x.Fecha is not null)
            .OrderByDescending(x => x.Fecha)
            .Skip(Math.Max(1, conservar))
            .Select(x => x.Nombre);

    /// <summary>Cuándo toca la siguiente copia automática: hoy a la hora configurada, o mañana si ya pasó.</summary>
    public static DateTime ProximaCopia(DateTime ahoraLocal, TimeOnly hora)
    {
        var hoy = ahoraLocal.Date + hora.ToTimeSpan();
        return hoy > ahoraLocal ? hoy : hoy.AddDays(1);
    }

    private static ResultadoRespaldoDto Fallo(DateTimeOffset fecha, string mensaje) => new(false, fecha, null, 0, mensaje);

    private static void BorrarSinError(string ruta)
    {
        try
        {
            File.Delete(ruta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
