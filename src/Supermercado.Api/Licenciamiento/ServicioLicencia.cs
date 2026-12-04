using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Supermercado.Api.Datos;
using Supermercado.Contratos.Licencias;
using Supermercado.Licencias;

namespace Supermercado.Api.Licenciamiento;

public sealed class ServicioLicencia(IConfiguration configuracion, IHostEnvironment entorno, ILogger<ServicioLicencia> log,
    TimeProvider reloj, IdentidadEquipo equipo)
{
    public const int MaximoBytes = 16 * 1024;
    private readonly SemaphoreSlim _candado = new(1);
    private DateTimeOffset? _inicioObservacion;
    private long _marcaObservacion;
    private DateTimeOffset? _ultimaObservacion;
    private string Ruta => Path.GetFullPath(configuracion["Licencia:Archivo"] ?? "licencia.lic", entorno.ContentRootPath);
    private string RutaPrueba => Path.Combine(Path.GetDirectoryName(Ruta)!, "DatosLicencia", "estado-prueba.json");

    private sealed record RegistroPrueba(DateTimeOffset? InicioUtc, DateTimeOffset UltimaUtc)
    {
        public bool Valido => InicioUtc is { } inicio && inicio >= DateTimeOffset.UnixEpoch &&
            inicio <= UltimaUtc && inicio <= DateTimeOffset.MaxValue.AddDays(-Planes.DiasDePrueba);
    }

    public ResultadoLicencia Leer() => Leer(reloj.GetUtcNow());

    private ResultadoLicencia Leer(DateTimeOffset ahora)
    {
        try
        {
            using var archivo = new FileStream(Ruta, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (archivo.Length > MaximoBytes)
                return ResultadoLicencia.Invalida("El archivo de licencia supera el tamaño permitido.");
            using var lector = new StreamReader(archivo);
            return Verificar(lector.ReadToEnd(), ahora);
        }
        catch (FileNotFoundException)
        {
            return ResultadoLicencia.Invalida("La prueba de 30 días empieza al usar Afin POS.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo leer el archivo de licencia.");
            return ResultadoLicencia.Invalida("No se pudo leer el archivo de licencia.");
        }
    }

    private ResultadoLicencia Verificar(string contenido, DateTimeOffset ahora)
    {
        var hoy = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ahora, reloj.LocalTimeZone).Date);
        var claveLocal = configuracion["Licencia:ClaveLocal"] ?? ClavePublica.Valor;
        var local = FirmaLicencias.Verificar(contenido, claveLocal, hoy);
        if (local.Datos is { } datosLocal)
        {
            if (string.Equals(datosLocal.Plan, Planes.Prueba, StringComparison.OrdinalIgnoreCase))
                return ResultadoLicencia.Invalida("Afin POS inicia la prueba automáticamente.");

            var planLocal = string.Equals(datosLocal.Plan, Planes.Local, StringComparison.OrdinalIgnoreCase);
            if (planLocal && (datosLocal.VenceEl is not null || !EquipoLicenciaDto.EsValido(datosLocal.IdEquipo)))
                return ResultadoLicencia.Invalida("La licencia Local debe ser permanente y pertenecer a un equipo.");
            if (datosLocal.IdEquipo is not null && datosLocal.IdEquipo != equipo.Id)
                return ResultadoLicencia.Invalida("La licencia corresponde a otro equipo.");
        }
        return local;
    }

    public async Task<ResultadoLicencia> RevisarAsync(PosDbContext db, CancellationToken ct) =>
        (await ObservarAsync(db, ct)).Licencia;

    internal async Task<ResultadoLicencia> RevisarAlArrancarAsync(PosDbContext db) =>
        (await ObservarAsync(db, CancellationToken.None, iniciar: false)).Licencia;

    internal async Task<(ResultadoLicencia Licencia, DateTimeOffset Ahora)> ObservarAsync(PosDbContext db, CancellationToken ct,
        bool iniciar = true)
    {
        await _candado.WaitAsync(ct);
        try
        {
            var ahora = reloj.GetUtcNow();
            var licencia = Leer(ahora);
            if (licencia.Valida)
                return (licencia, ahora);

            var rutaPrueba = RutaPrueba;
            var registroDb = await db.Database.SqlQuery<RegistroPrueba>($"""
                SELECT inicio_utc AS "InicioUtc", ultima_utc AS "UltimaUtc" FROM reloj_licencia WHERE id = 1
                """).SingleOrDefaultAsync(ct);
            RegistroPrueba? registroArchivo = null;
            try
            {
                await using var archivo = File.OpenRead(rutaPrueba);
                registroArchivo = archivo.Length <= MaximoBytes ? await JsonSerializer.DeserializeAsync<RegistroPrueba>(archivo, cancellationToken: ct) : null;
                if (registroArchivo is not { Valido: true })
                    throw new JsonException("El registro de la prueba tiene datos inválidos.");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // La primera ejecución o una reinstalación puede tener el registro solo en PostgreSQL.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                log.LogWarning(ex, "No se pudo leer el registro local de la prueba.");
                registroArchivo = null;
                if (registroDb?.InicioUtc is null)
                    return (ResultadoLicencia.Invalida("No se pudo recuperar el registro de la prueba."), ahora);
            }

            var inicio = registroArchivo?.InicioUtc;
            if (registroDb?.InicioUtc is { } desdeDb && (inicio is null || desdeDb < inicio))
                inicio = desdeDb;
            if (inicio is null && !iniciar)
                return (licencia, ahora);
            inicio ??= ahora;

            var marca = reloj.GetTimestamp();
            // El temporizador monotónico también detecta un reloj detenido durante esta ejecución.
            if (ahora < inicio || ahora < registroDb?.UltimaUtc || ahora < registroArchivo?.UltimaUtc ||
                ahora < _ultimaObservacion || ahora < DateTimeOffset.UnixEpoch ||
                inicio < DateTimeOffset.UnixEpoch || ahora > DateTimeOffset.MaxValue.AddDays(-Planes.DiasDePrueba) ||
                (_inicioObservacion is { } baseUtc &&
                 ahora - baseUtc + TimeSpan.FromMinutes(2) < reloj.GetElapsedTime(_marcaObservacion, marca)))
                return (RelojIncorrecto(), ahora);

            // La comparación y el avance son atómicos. Una fecha rechazada nunca reemplaza el máximo.
            var registros = await db.Database.SqlQuery<RegistroPrueba>($"""
                INSERT INTO reloj_licencia (id, inicio_utc, ultima_utc) VALUES (1, {inicio.Value}, {ahora})
                ON CONFLICT (id) DO UPDATE SET inicio_utc = LEAST(reloj_licencia.inicio_utc, EXCLUDED.inicio_utc),
                    ultima_utc = EXCLUDED.ultima_utc
                WHERE reloj_licencia.ultima_utc <= EXCLUDED.ultima_utc
                RETURNING inicio_utc AS "InicioUtc", ultima_utc AS "UltimaUtc"
                """).ToListAsync(ct);
            if (registros.SingleOrDefault() is not { Valido: true, InicioUtc: { } inicioGuardado } guardado)
                return (RelojIncorrecto(), ahora);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(rutaPrueba)!);
                await EscribirArchivoAsync(rutaPrueba, JsonSerializer.Serialize(guardado), ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "No se pudo guardar el registro local de la prueba. El registro está en PostgreSQL.");
            }

            if (_inicioObservacion is null)
            {
                _inicioObservacion = ahora;
                _marcaObservacion = marca;
            }
            _ultimaObservacion = ahora;
            var vence = inicioGuardado.AddDays(Planes.DiasDePrueba);
            if (ahora >= vence)
                return (new(false, null, "La prueba de 30 días terminó. Instale una licencia Local para volver a vender.", vence), ahora);

            return (new(true, new DatosLicencia
            {
                Cliente = "Afin POS",
                Plan = Planes.Prueba,
                Modulos = Planes.Predefinidos[Planes.Local],
                EmitidaEl = DateOnly.FromDateTime(inicioGuardado.UtcDateTime),
            }, "Prueba de Afin POS activa.", vence), ahora);
        }
        finally
        {
            _candado.Release();
        }
    }

    internal async Task<ResultadoLicencia> InstalarAsync(string? contenido, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contenido) || System.Text.Encoding.UTF8.GetByteCount(contenido) > MaximoBytes)
            return ResultadoLicencia.Invalida("El archivo de licencia está vacío o supera el tamaño permitido.");
        await _candado.WaitAsync(ct);
        try
        {
            var resultado = Verificar(contenido, reloj.GetUtcNow());
            if (!resultado.Valida)
                return resultado;
            await EscribirArchivoAsync(Ruta, contenido, ct);
            return resultado;
        }
        finally
        {
            _candado.Release();
        }
    }

    private static async Task EscribirArchivoAsync(string ruta, string contenido, CancellationToken ct)
    {
        var temporal = ruta + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporal, contenido, ct);
            File.Move(temporal, ruta, overwrite: true);
        }
        finally
        {
            File.Delete(temporal);
        }
    }

    private static ResultadoLicencia RelojIncorrecto() =>
        ResultadoLicencia.Invalida("El reloj de Windows está atrasado respecto de un registro anterior. Corrija la fecha y la hora para volver a vender.");
}
