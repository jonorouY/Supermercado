using Supermercado.Api.Datos;
using Supermercado.Contratos.Licencias;
using Supermercado.Licencias;

namespace Supermercado.Api.Licenciamiento;

public static class RequiereModuloExtensions
{
    internal static IResult? ErrorOperacion(ResultadoLicencia estado) =>
        estado.Valida ? null : Results.Problem(title: "Se requiere una licencia activa",
            detail: estado.Mensaje, statusCode: StatusCodes.Status403Forbidden);

    internal static TBuilder RequiereLicenciaParaCambios<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var solicitud = contexto.HttpContext.Request;
            if (!HttpMethods.IsGet(solicitud.Method) && !HttpMethods.IsHead(solicitud.Method))
            {
                var servicios = contexto.HttpContext.RequestServices;
                var estado = await servicios.GetRequiredService<ServicioLicencia>().RevisarAsync(
                    servicios.GetRequiredService<PosDbContext>(), contexto.HttpContext.RequestAborted);
                if (ErrorOperacion(estado) is { } rechazo)
                    return rechazo;
            }
            return await siguiente(contexto);
        });
        return builder;
    }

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
            var estado = licencia.Leer();
            if (!estado.Permite(modulo))
            {
                return Results.Problem(
                    title: "Módulo no incluido en la licencia",
                    detail: $"El módulo '{modulo}' no está activo en el plan actual ({estado.Plan}).",
                    statusCode: StatusCodes.Status403Forbidden);
            }
            return await siguiente(contexto);
        });
        return builder;
    }
}
