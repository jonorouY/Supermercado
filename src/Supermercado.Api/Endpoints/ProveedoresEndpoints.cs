using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Licenciamiento;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Proveedores;

namespace Supermercado.Api.Endpoints;

/// <summary>Proveedores: lista de contactos para hacer pedidos. Solo administradores.</summary>
public static class ProveedoresEndpoints
{
    public static void MapProveedores(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Proveedores).WithTags("Proveedores").RequireAuthorization(Politicas.Con(Permiso.Proveedores))
            .RequiereLicenciaParaCambios();
        grupo.MapGet("/", Listar);
        grupo.MapPost("/", Crear);
        grupo.MapPut("/{id:int}", Actualizar);
        grupo.MapDelete("/{id:int}", Eliminar);
    }

    /// <summary>Todos, en orden alfabético; con buscar, los que coinciden por nombre, NIT o contacto.</summary>
    private static async Task<IResult> Listar(PosDbContext db, string? buscar, CancellationToken ct)
    {
        var consulta = db.Proveedores.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var texto = Busqueda.Patron(buscar);
            consulta = consulta.Where(p => EF.Functions.Like(PosDbContext.SinTildes(p.Nombre), texto)
                                           || (p.Nit != null && EF.Functions.ILike(p.Nit, texto))
                                           || (p.Contacto != null && EF.Functions.Like(PosDbContext.SinTildes(p.Contacto), texto)));
        }
        var proveedores = await consulta.OrderBy(p => p.Nombre).ToListAsync(ct);
        return Results.Ok(proveedores.Select(ADto).ToList());
    }

    private static async Task<IResult> Crear(GuardarProveedorDto datos, PosDbContext db, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var proveedor = new Proveedor();
        Copiar(datos.Limpio(), proveedor);
        db.Proveedores.Add(proveedor);
        await db.SaveChangesAsync(ct);
        return Results.Created($"{Rutas.Proveedores}/{proveedor.Id}", ADto(proveedor));
    }

    private static async Task<IResult> Actualizar(int id, GuardarProveedorDto datos, PosDbContext db, CancellationToken ct)
    {
        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var proveedor = await db.Proveedores.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (proveedor is null)
            return Results.NotFound();

        Copiar(datos.Limpio(), proveedor);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ADto(proveedor));
    }

    private static async Task<IResult> Eliminar(int id, PosDbContext db, CancellationToken ct)
    {
        var borrados = await db.Proveedores.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
        return borrados == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static void Copiar(GuardarProveedorDto d, Proveedor p)
    {
        p.Nombre = d.Nombre;
        p.Nit = d.Nit;
        p.Telefono = d.Telefono;
        p.Contacto = d.Contacto;
        p.DiasVisita = d.DiasVisita;
        p.Notas = d.Notas;
    }

    private static ProveedorDto ADto(Proveedor p) =>
        new(p.Id, p.Nombre, p.Nit, p.Telefono, p.Contacto, p.DiasVisita, p.Notas);
}
