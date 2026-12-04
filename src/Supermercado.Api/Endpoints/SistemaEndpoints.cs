using Microsoft.AspNetCore.Mvc;
using Supermercado.Api.Datos;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;

namespace Supermercado.Api.Endpoints;

/// <summary>Endpoints generales: estado del servidor y de la licencia.</summary>
public static class SistemaEndpoints
{
    public static void MapSistema(this IEndpointRouteBuilder app)
    {
        // Las cajas lo usan para saber si el servidor está encendido.
        app.MapGet(Rutas.Salud, () => Results.Ok(new { estado = "ok" })).WithTags("Sistema");

        // Las cajas lo consultan para mostrar u ocultar opciones según el plan.
        var licencias = app.MapGroup(Rutas.Licencia).WithTags("Sistema");
        licencias.MapGet("/", async (ServicioLicencia licencia, PosDbContext db, CancellationToken ct) =>
            Results.Ok((await licencia.RevisarAsync(db, ct)).ADto()))
            .RequireAuthorization();
        licencias.MapGet("/equipo", (IdentidadEquipo identidad) => identidad.Id is { } equipo
            ? Results.Ok(new EquipoLicenciaDto(equipo))
            : Results.Problem(detail: "El servidor no proporciona un identificador SMBIOS válido.", statusCode: 422))
            .RequireAuthorization(Politicas.Administrador);
        licencias.MapPost("/local", async (ArchivoLicenciaDto archivo, ServicioLicencia licencias, CancellationToken ct) =>
        {
            var resultado = await licencias.InstalarAsync(archivo.Contenido, ct);
            return resultado.Valida ? Results.Ok(resultado.ADto()) : Results.Problem(detail: resultado.Mensaje, statusCode: 422);
        }).WithMetadata(new RequestSizeLimitAttribute(128 * 1024)).RequireAuthorization(Politicas.Administrador);
    }
}
