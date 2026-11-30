using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;

namespace Supermercado.Api.Endpoints;

/// <summary>Crear, consultar y modificar usuarios. Solo administradores.</summary>
public static class UsuariosEndpoints
{
    public static void MapUsuarios(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Usuarios)
            .WithTags("Usuarios")
            .RequireAuthorization(Politicas.Administrador);

        grupo.MapGet("/", Listar);
        grupo.MapPost("/", Crear);
        grupo.MapPut("/{id:int}", Actualizar);
    }

    private static async Task<IResult> Listar(PosDbContext db, CancellationToken ct)
    {
        var usuarios = await db.Usuarios.AsNoTracking()
            .OrderByDescending(u => u.Activo).ThenBy(u => u.Nombre)
            .ToListAsync(ct);
        return Results.Ok(usuarios.Select(ADto));
    }

    private static async Task<IResult> Crear(GuardarUsuarioDto datos, PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar(esNuevo: true);
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var nombreUsuario = Claves.NormalizarUsuario(datos.NombreUsuario);
        if (await db.Usuarios.AnyAsync(u => u.NombreUsuario == nombreUsuario, ct))
            return UsuarioRepetido(nombreUsuario);

        var ahora = reloj.GetUtcNow();
        var usuario = new Usuario
        {
            Nombre = datos.Nombre.Trim(),
            NombreUsuario = nombreUsuario,
            ClaveHash = HashClaves.Crear(datos.Clave!),
            Rol = datos.Rol,
            Activo = datos.Activo,
            DebeCambiarClave = datos.DebeCambiarClave,
            CreadoEl = ahora,
            ActualizadoEl = ahora,
        };
        db.Usuarios.Add(usuario);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SesionEndpoints.EsRepetido(ex))
        {
            return UsuarioRepetido(nombreUsuario);
        }

        return Results.Created($"{Rutas.Usuarios}/{usuario.Id}", ADto(usuario));
    }

    private static async Task<IResult> Actualizar(int id, GuardarUsuarioDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var errores = datos.Validar(esNuevo: false);
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null)
            return Results.NotFound();

        var nombreUsuario = Claves.NormalizarUsuario(datos.NombreUsuario);
        if (await db.Usuarios.AnyAsync(u => u.NombreUsuario == nombreUsuario && u.Id != id, ct))
            return UsuarioRepetido(nombreUsuario);

        var esYo = usuario.Id == yo.UsuarioId();
        if (esYo && !datos.Activo)
            return Problema("No puede desactivar su propio usuario.");
        if (esYo && datos.Rol != Rol.Administrador)
            return Problema("No puede quitarse a sí mismo el rol de administrador. Pídaselo a otro administrador.");

        // Siempre debe quedar al menos un administrador activo, o nadie podría administrar el programa.
        var dejaDeSerAdmin = usuario is { Rol: Rol.Administrador, Activo: true } && (datos.Rol != Rol.Administrador || !datos.Activo);
        if (dejaDeSerAdmin && !await db.Usuarios.AnyAsync(u => u.Id != id && u.Activo && u.Rol == Rol.Administrador, ct))
            return Problema("Debe quedar al menos un administrador activo.");

        var claveNueva = !string.IsNullOrEmpty(datos.Clave);
        var cambiaSeguridad = claveNueva || !datos.Activo || usuario.Rol != datos.Rol;

        // Un cajero que pasa a administrador quizás tiene un PIN corto: debe ponerse una contraseña
        // de administrador la próxima vez que ingrese.
        if (datos.Rol == Rol.Administrador && usuario.Rol != Rol.Administrador && !claveNueva)
            usuario.DebeCambiarClave = true;

        usuario.Nombre = datos.Nombre.Trim();
        usuario.NombreUsuario = nombreUsuario;
        usuario.Rol = datos.Rol;
        usuario.Activo = datos.Activo;
        usuario.ActualizadoEl = reloj.GetUtcNow();
        if (claveNueva)
        {
            usuario.ClaveHash = HashClaves.Crear(datos.Clave!);
            usuario.DebeCambiarClave = datos.DebeCambiarClave;
            usuario.IntentosFallidos = 0;
            usuario.BloqueadoHasta = null;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SesionEndpoints.EsRepetido(ex))
        {
            return UsuarioRepetido(nombreUsuario);
        }

        // Si se desactivó, cambió de rol o se le puso otra contraseña, tiene que volver a ingresar
        // (menos el administrador que está haciendo el cambio sobre sí mismo).
        if (cambiaSeguridad)
        {
            var sesionActual = yo.SesionId();
            await db.Sesiones.Where(s => s.UsuarioId == id && s.Id != sesionActual).ExecuteDeleteAsync(ct);
        }

        return Results.Ok(ADto(usuario));
    }

    private static IResult UsuarioRepetido(string nombreUsuario) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarUsuarioDto.NombreUsuario)] = [$"Ya existe un usuario '{nombreUsuario}'."],
        });

    private static IResult Problema(string mensaje) =>
        Results.Problem(title: "No se puede guardar", detail: mensaje, statusCode: StatusCodes.Status409Conflict);

    public static UsuarioDto ADto(Usuario u) => new(u.Id, u.Nombre, u.NombreUsuario, u.Rol, u.Activo, u.DebeCambiarClave);
}
