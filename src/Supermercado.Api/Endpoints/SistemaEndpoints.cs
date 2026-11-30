using Supermercado.Api.Licenciamiento;
using Supermercado.Contratos;

namespace Supermercado.Api.Endpoints;

/// <summary>Endpoints generales: estado del servidor y de la licencia.</summary>
public static class SistemaEndpoints
{
    public static void MapSistema(this IEndpointRouteBuilder app)
    {
        // Las cajas lo usan para saber si el servidor está encendido.
        app.MapGet(Rutas.Salud, () => Results.Ok(new { estado = "ok" })).WithTags("Sistema");

        // Las cajas lo consultan para mostrar u ocultar opciones según el plan.
        app.MapGet(Rutas.Licencia, (ServicioLicencia licencia) => Results.Ok(licencia.Actual.ADto())).WithTags("Sistema");
    }
}
