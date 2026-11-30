using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Endpoints;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;

var builder = WebApplication.CreateBuilder(args);

// Permite instalar el servidor como Servicio de Windows más adelante (arranca solo al prender el PC).
builder.Services.AddWindowsService(opciones => opciones.ServiceName = "Supermercado POS Servidor");

var cadenaConexion = builder.Configuration.GetConnectionString("Pos")
    ?? throw new InvalidOperationException("Falta 'ConnectionStrings:Pos' en appsettings.json.");

builder.Services.AddDbContextPool<PosDbContext>(opciones => opciones.UseNpgsql(cadenaConexion));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ServicioLicencia>();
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
            "contraseña en appsettings.json (ConnectionStrings:Pos) sea la correcta.");
        throw;
    }
}

// Revisa la licencia al arrancar para que el resultado salga en la consola.
_ = app.Services.GetRequiredService<ServicioLicencia>().Actual;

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
app.MapVentas();
app.MapSesion();
app.MapUsuarios();
app.MapTurnos();

app.Run();

// Necesario para pruebas de integración futuras (WebApplicationFactory).
public partial class Program;
