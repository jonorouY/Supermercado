using Supermercado.Api.Respaldos;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Respaldos;

namespace Supermercado.Api.Endpoints;

/// <summary>Copias de seguridad: ver cómo van y sacar una a mano. Solo administradores.</summary>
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

        // Carpeta, carpeta extra, hora y cuántas guardar (F10 → Copias de seguridad).
        grupo.MapPut("/configuracion", (ConfiguracionRespaldosDto datos, ServicioRespaldo respaldo) =>
        {
            var errores = respaldo.GuardarConfiguracion(datos);
            return errores.Count > 0 ? Results.ValidationProblem(errores) : Results.Ok(respaldo.Estado());
        });
    }
}
