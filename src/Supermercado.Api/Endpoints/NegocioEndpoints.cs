using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Negocio;

namespace Supermercado.Api.Endpoints;

/// <summary>Datos del negocio que salen en el tiquete. Los ven todas las cajas; los cambia un administrador.</summary>
public static class NegocioEndpoints
{
    public static void MapNegocio(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Negocio).WithTags("Negocio").RequireAuthorization();
        grupo.MapGet("/", Obtener);
        grupo.MapPut("/", Guardar).RequireAuthorization(Politicas.Administrador);
    }

    /// <summary>Si todavía no se han llenado, devuelve los datos vacíos (el tiquete sale sin encabezado).</summary>
    private static async Task<IResult> Obtener(PosDbContext db, CancellationToken ct)
    {
        var datos = await db.DatosNegocio.AsNoTracking().FirstOrDefaultAsync(d => d.Id == DatosNegocio.IdUnico, ct);
        return Results.Ok(datos is null ? DatosNegocioDto.Vacio : ADto(datos));
    }

    private static async Task<IResult> Guardar(DatosNegocioDto datos, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var limpio = datos.Limpio();
        var fila = await db.DatosNegocio.FirstOrDefaultAsync(d => d.Id == DatosNegocio.IdUnico, ct);
        if (fila is null)
        {
            fila = new DatosNegocio();
            db.DatosNegocio.Add(fila);
        }

        fila.Nombre = limpio.Nombre;
        fila.RazonSocial = limpio.RazonSocial;
        fila.Nit = limpio.Nit;
        fila.Direccion = limpio.Direccion;
        fila.Ciudad = limpio.Ciudad;
        fila.Telefono = limpio.Telefono;
        fila.Encabezado = limpio.Encabezado;
        fila.MensajePie = limpio.MensajePie;
        fila.DescuentoMaximoCajero = limpio.DescuentoMaximoCajero;
        fila.ActualizadoEl = reloj.GetUtcNow();

        await db.SaveChangesAsync(ct);
        return Results.Ok(ADto(fila));
    }

    private static DatosNegocioDto ADto(DatosNegocio d) =>
        new(d.Nombre, d.RazonSocial, d.Nit, d.Direccion, d.Ciudad, d.Telefono, d.Encabezado, d.MensajePie,
            d.DescuentoMaximoCajero);
}
