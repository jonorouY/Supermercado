using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Supermercado.Api.Licenciamiento;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Licencias;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Levanta el servidor completo en memoria contra una base de datos PostgreSQL de pruebas
/// ("supermercado_pos_pruebas"), que se borra y se crea de nuevo en cada corrida.
/// La conexión sale de la variable de entorno POS_PRUEBAS_CONEXION o, si no existe, de
/// src/Supermercado.Api/appsettings.Local.json (solo se cambia el nombre de la base de datos).
/// Si no hay PostgreSQL, las pruebas que lo necesitan se omiten.
/// </summary>
public sealed class ServidorDePrueba : IAsyncLifetime
{
    public const string BaseDePruebas = "supermercado_pos_pruebas";
    public const int NumeroCaja = 1;

    private static readonly Lazy<string?> Conexion = new(BuscarConexion);
    private WebApplicationFactory<Program>? _fabrica;

    /// <summary>Cliente que ya ingresó como administrador y tiene un turno abierto en la caja 1.</summary>
    public HttpClient Admin { get; private set; } = null!;

    /// <summary>Por qué no se pueden correr las pruebas, o null si hay PostgreSQL.</summary>
    public static string? MotivoParaOmitir => Conexion.Value is null
        ? "No hay PostgreSQL disponible (configure POS_PRUEBAS_CONEXION o appsettings.Local.json)."
        : null;

    public async Task InitializeAsync()
    {
        if (Conexion.Value is not { } conexion)
            return;

        await BorrarBaseDePruebasAsync(conexion);

        // Las variables de entorno tienen prioridad sobre appsettings.Local.json (ver Program.cs).
        Environment.SetEnvironmentVariable("ConnectionStrings__Pos", conexion);
        // Las copias de seguridad de las pruebas van a una carpeta temporal y nunca son automáticas.
        Environment.SetEnvironmentVariable("Respaldos__Automatico", "false");
        Environment.SetEnvironmentVariable("Respaldos__Carpeta", CarpetaCopias);
        Environment.SetEnvironmentVariable("Respaldos__ArchivoConfiguracion", Path.Combine(CarpetaCopias, "respaldos.json"));
        Directory.CreateDirectory(CarpetaCopias);
        var archivoLicencia = Path.Combine(CarpetaCopias, "pruebas.lic");
        var (privada, publica) = FirmaLicencias.CrearParDeClaves();
        await File.WriteAllTextAsync(archivoLicencia, FirmaLicencias.Emitir(new DatosLicencia
        {
            Cliente = "Pruebas de integración",
            Plan = "Premium",
            Modulos = Enum.GetValues<Modulo>(),
            EmitidaEl = DateOnly.FromDateTime(DateTime.Today),
        }, privada));
        Environment.SetEnvironmentVariable("Licencia__Archivo", archivoLicencia);
        Environment.SetEnvironmentVariable("Licencia__ClaveLocal", publica);
        _fabrica = new WebApplicationFactory<Program>();
        Admin = _fabrica.CreateClient();

        var respuesta = await Admin.PostAsJsonAsync(Rutas.Sesion + "/administrador-inicial",
            new CrearAdministradorInicialDto("Administrador de pruebas", "admin", "clave-de-pruebas"));
        respuesta.EnsureSuccessStatusCode();
        var sesion = (await respuesta.Content.ReadFromJsonAsync<SesionDto>())!;
        Admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);

        (await Admin.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(NumeroCaja, 0m))).EnsureSuccessStatusCode();
    }

    /// <summary>Un cliente que no ha ingresado (para probar que se exige sesión).</summary>
    public HttpClient CrearClienteSinSesion() =>
        _fabrica?.CreateClient() ?? throw new InvalidOperationException("No hay PostgreSQL para las pruebas.");

    internal WebApplicationFactory<Program> CrearServidorConLicencia(string archivo, string claveLocal,
        IdentidadEquipo equipo, TimeProvider reloj) =>
        _fabrica!.WithWebHostBuilder(host =>
        {
            host.ConfigureAppConfiguration((_, configuracion) => configuracion.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Licencia:Archivo"] = archivo,
                    ["Licencia:ClaveLocal"] = claveLocal,
                }));
            host.ConfigureTestServices(servicios =>
            {
                servicios.AddSingleton(equipo);
                servicios.AddSingleton(reloj);
            });
        });

    /// <summary>Carpeta temporal donde las pruebas guardan las copias de seguridad (se borra al terminar).</summary>
    public string CarpetaCopias { get; } = Path.Combine(Path.GetTempPath(), "supermercado_pruebas_copias_" + Guid.NewGuid().ToString("N")[..8]);

    public async Task DisposeAsync()
    {
        if (_fabrica is not null)
        {
            await _fabrica.DisposeAsync();
            Environment.SetEnvironmentVariable("Licencia__Archivo", null);
            Environment.SetEnvironmentVariable("Licencia__ClaveLocal", null);
        }
        if (Directory.Exists(CarpetaCopias))
            Directory.Delete(CarpetaCopias, recursive: true);
    }

    private static async Task BorrarBaseDePruebasAsync(string conexion)
    {
        var aServidor = new NpgsqlConnectionStringBuilder(conexion) { Database = "postgres" }.ConnectionString;
        await using var db = new NpgsqlConnection(aServidor);
        await db.OpenAsync();
        await using var comando = new NpgsqlCommand($"DROP DATABASE IF EXISTS {BaseDePruebas} WITH (FORCE)", db);
        await comando.ExecuteNonQueryAsync();
    }

    private static string? BuscarConexion()
    {
        var texto = Environment.GetEnvironmentVariable("POS_PRUEBAS_CONEXION") ?? LeerDeAppsettingsLocal();
        if (string.IsNullOrWhiteSpace(texto) || texto.Contains("CAMBIAR_CLAVE", StringComparison.Ordinal))
            return null;

        var conexion = new NpgsqlConnectionStringBuilder(texto) { Database = BaseDePruebas, Timeout = 3 };

        // ¿Responde PostgreSQL?
        try
        {
            using var db = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(conexion.ConnectionString)
                { Database = "postgres" }.ConnectionString);
            db.Open();
        }
        catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException)
        {
            return null;
        }

        return conexion.ConnectionString;
    }

    private static string? LeerDeAppsettingsLocal()
    {
        for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta is not null; carpeta = carpeta.Parent)
        {
            var archivo = Path.Combine(carpeta.FullName, "src", "Supermercado.Api", "appsettings.Local.json");
            if (!File.Exists(archivo))
                continue;

            using var json = JsonDocument.Parse(File.ReadAllText(archivo));
            return json.RootElement.TryGetProperty("ConnectionStrings", out var cadenas)
                   && cadenas.TryGetProperty("Pos", out var pos)
                ? pos.GetString()
                : null;
        }
        return null;
    }
}

/// <summary>
/// Todas las clases de pruebas con PostgreSQL comparten un mismo servidor y corren una tras otra
/// (si no, cada una borraría la base de pruebas mientras la otra la usa).
/// </summary>
[CollectionDefinition(Nombre)]
public sealed class ColeccionPostgres : ICollectionFixture<ServidorDePrueba>
{
    public const string Nombre = "PostgreSQL";
}

/// <summary>Prueba que necesita PostgreSQL: se omite (no falla) si no está disponible.</summary>
public sealed class FactConPostgresAttribute : FactAttribute
{
    public FactConPostgresAttribute() => Skip = ServidorDePrueba.MotivoParaOmitir;
}
