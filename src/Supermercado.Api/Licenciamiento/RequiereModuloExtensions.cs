using Supermercado.Contratos.Licencias;

namespace Supermercado.Api.Licenciamiento;

public static class RequiereModuloExtensions
{
    /// <summary>
    /// Bloquea un endpoint (o un grupo de endpoints) si la licencia no incluye el módulo.
    /// Ejemplo: <c>app.MapGroup("/api/reportes").RequiereModulo(Modulo.Reportes);</c>
    /// </summary>
    public static TBuilder RequiereModulo<TBuilder>(this TBuilder builder, Modulo modulo)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var licencia = contexto.HttpContext.RequestServices.GetRequiredService<ServicioLicencia>();
            if (!licencia.Permite(modulo))
            {
                return Results.Problem(
                    title: "Módulo no incluido en la licencia",
                    detail: $"El módulo '{modulo}' no está activo en el plan actual ({licencia.Actual.Plan}).",
                    statusCode: StatusCodes.Status403Forbidden);
            }
            return await siguiente(contexto);
        });
        return builder;
    }
}
