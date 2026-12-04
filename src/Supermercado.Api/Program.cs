using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Endpoints;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Respaldos;
using Supermercado.Api.Seguridad;

var builder = WebApplication.CreateBuilder(args);

// Permite instalar el servidor como Servicio de Windows más adelante (arranca solo al prender el PC).
builder.Services.AddWindowsService(opciones => opciones.ServiceName = "Supermercado POS Servidor");

// La contraseña real de PostgreSQL va en appsettings.Local.json (no se sube a git) o en la variable
// de entorno ConnectionStrings__Pos. Se vuelven a agregar las variables de entorno y la línea de
// comandos para que sigan teniendo prioridad sobre el archivo local.
// En un PC instalado, el instalador deja la conexión (con su contraseña generada) en
// C:\ProgramData\SupermercadoPOS\servidor.json, junto a los datos: así sobrevive a reinstalar el programa.
builder.Configuration
    .AddJsonFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SupermercadoPOS", "servidor.json"),
        optional: true, reloadOnChange: false)
    .AddJsonFile(Path.Combine(builder.Environment.ContentRootPath, "appsettings.Local.json"), optional: true, reloadOnChange: false)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

var cadenaConexion = builder.Configuration.GetConnectionString("Pos")
    ?? throw new InvalidOperationException("Falta 'ConnectionStrings:Pos' en appsettings.Local.json.");
if (cadenaConexion.Contains("CAMBIAR_CLAVE", StringComparison.Ordinal))
    throw new InvalidOperationException(
        "Falta la contraseña de PostgreSQL. Cree src/Supermercado.Api/appsettings.Local.json con " +
        "ConnectionStrings:Pos (vea el README, sección 2).");

builder.Services.AddDbContextPool<PosDbContext>(opciones => opciones.UseNpgsql(cadenaConexion));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => IdentidadEquipo.Detectar());
builder.Services.AddSingleton<ServicioLicencia>();

// Copias de seguridad de la base de datos (todos los días, y a mano desde F10 en la caja).
builder.Services.Configure<OpcionesRespaldo>(builder.Configuration.GetSection(OpcionesRespaldo.Seccion));
builder.Services.AddSingleton<ServicioRespaldo>();
builder.Services.AddHostedService<RespaldoAutomatico>();
builder.Services.AddSeguridad(); // usuarios: quién ingresó y qué puede hacer
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

// Crea o actualiza las tablas de la base de datos al arrancar.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PosDbContext>();
    try
    {
        db.Database.Migrate();
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(ex,
            "No se pudo conectar a PostgreSQL. Revise que esté instalado y encendido, y que la " +
            "contraseña en appsettings.Local.json (ConnectionStrings:Pos) sea la correcta.");
        throw;
    }
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PosDbContext>();
    var licencia = await app.Services.GetRequiredService<ServicioLicencia>().RevisarAlArrancarAsync(db);
    app.Logger.LogInformation("Licencia: {Mensaje}", licencia.Mensaje);
}

app.UseExceptionHandler();
app.UseStatusCodePages(); // 401/403 sin texto llegan con una explicación
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    // Documentación interactiva para probar la API: http://localhost:5080/scalar
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapGet("/", () => Results.Redirect(app.Environment.IsDevelopment() ? "/scalar" : "/api/salud"))
    .ExcludeFromDescription();

app.MapSistema();
app.MapProductos();
app.MapCategorias();
app.MapClientes();
app.MapProveedores();
app.MapVentas();
app.MapVentasEnEspera();
app.MapSesion();
app.MapUsuarios();
app.MapTurnos();
app.MapNegocio();
app.MapRespaldos();
app.MapReportes();

app.Run();

// Necesario para pruebas de integración futuras (WebApplicationFactory).
public partial class Program;
