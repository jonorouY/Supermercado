using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Respaldos;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Respaldos;

namespace Supermercado.Api.Endpoints;

/// <summary>Copias de seguridad: ver cómo van, sacar una a mano y restaurar una. Solo administradores.</summary>
public static class RespaldosEndpoints
{
    public static void MapRespaldos(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Respaldos)
            .WithTags("Copias de seguridad")
            .RequireAuthorization(Politicas.Administrador);

        grupo.MapGet("/", (ServicioRespaldo respaldo) => Results.Ok(respaldo.Estado()));
        grupo.MapPost("/", async (ServicioRespaldo respaldo, CancellationToken ct) =>
            Results.Ok(await respaldo.HacerCopiaAsync("a mano desde la caja", ct)));

        // Volver a una copia. Antes se guarda una copia de cómo está todo ahora. Luego se ponen al día las tablas,
        // por si la copia es de una versión anterior del programa.
        grupo.MapPost("/restaurar", async (RestaurarCopiaDto datos, ServicioRespaldo respaldo, PosDbContext db, CancellationToken ct) =>
        {
            var resultado = await respaldo.RestaurarAsync(datos.Nombre, ct);
            if (resultado.Exito)
                await db.Database.MigrateAsync(ct);
            return Results.Ok(resultado);
        });

        // Carpeta, carpeta extra, hora y cuántas guardar (F10 → Copias de seguridad).
        grupo.MapPut("/configuracion", (ConfiguracionRespaldosDto datos, ServicioRespaldo respaldo) =>
        {
            var errores = respaldo.GuardarConfiguracion(datos);
            return errores.Count > 0 ? Results.ValidationProblem(errores) : Results.Ok(respaldo.Estado());
        });
    }
}
