using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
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
        grupo.MapDelete("/{id:int}", Eliminar);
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
            Permisos = Permisos.Limpiar(datos.Permisos),
            Activo = datos.Activo,
            DebeCambiarClave = false, // se queda con la contraseña que le puso el administrador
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

        // Un cambio a la vez: dos administradores que se desactivan uno al otro no pueden dejar el programa sin ninguno.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await BloquearCambiosDeAdministradoresAsync(db, ct);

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

        // Un cajero que pasa a administrador quizás tiene un PIN corto: el administrador le escribe una contraseña
        // de administrador en el mismo momento (nadie tiene que cambiarla al entrar).
        if (datos.Rol == Rol.Administrador && usuario.Rol != Rol.Administrador && !claveNueva)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(datos.Clave)] = [$"Al pasarlo a administrador, escríbale una contraseña nueva (mínimo {Claves.MinimoAdministrador} caracteres)."],
            });

        usuario.Nombre = datos.Nombre.Trim();
        usuario.NombreUsuario = nombreUsuario;
        usuario.Rol = datos.Rol;
        usuario.Permisos = Permisos.Limpiar(datos.Permisos);
        usuario.Activo = datos.Activo;
        usuario.ActualizadoEl = reloj.GetUtcNow();
        if (claveNueva)
        {
            usuario.ClaveHash = HashClaves.Crear(datos.Clave!);
            usuario.DebeCambiarClave = false; // se queda con la contraseña que le puso el administrador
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
        await transaccion.CommitAsync(ct);

        return Results.Ok(ADto(usuario));
    }

    private static IResult UsuarioRepetido(string nombreUsuario) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [nameof(GuardarUsuarioDto.NombreUsuario)] = [$"Ya existe un usuario '{nombreUsuario}'."],
        });

    private static IResult Problema(string mensaje) =>
        Results.Problem(title: "No se puede guardar", detail: mensaje, statusCode: StatusCodes.Status409Conflict);


    /// <summary>
    /// Elimina un usuario que nunca trabajó (por ejemplo, creado por error). Si ya tiene ventas, turnos, retiros,
    /// abonos o movimientos de inventario, la base de datos no deja borrarlo (se perdería el historial):
    /// responde 409 para que se desactive en su lugar. Nadie se elimina a sí mismo ni al último administrador.
    /// </summary>
    private static async Task<IResult> Eliminar(int id, ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await BloquearCambiosDeAdministradoresAsync(db, ct);

        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null)
            return Results.NotFound();
        if (usuario.Id == yo.UsuarioId())
            return Problema("No puede eliminar su propio usuario.");
        if (usuario is { Rol: Rol.Administrador, Activo: true }
            && !await db.Usuarios.AnyAsync(u => u.Id != id && u.Activo && u.Rol == Rol.Administrador, ct))
            return Problema("Debe quedar al menos un administrador activo.");

        try
        {
            // Sus sesiones se borran solas; todo lo demás que lo nombra impide el borrado.
            await db.Usuarios.Where(u => u.Id == id).ExecuteDeleteAsync(ct);
            await transaccion.CommitAsync(ct);
        }
        catch (Exception ex) when (EsLlaveForanea(ex))
        {
            return Results.Problem(title: Problemas.UsuarioConHistorial,
                detail: $"{usuario.Nombre} ya tiene ventas, turnos u otros movimientos guardados. Para no perder ese historial, " +
                        "no se elimina: desactívelo (ya no podrá entrar a la caja).",
                statusCode: StatusCodes.Status409Conflict);
        }
        return Results.NoContent();
    }
    /// <summary>
    /// Los cambios que pueden quitar un administrador (desactivar, cambiar de rol, eliminar) se hacen de a uno, para que
    /// la revisión de "debe quedar al menos uno" no la pasen dos a la vez. Se suelta al terminar la transacción.
    /// </summary>
    private static Task BloquearCambiosDeAdministradoresAsync(PosDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7002)", ct);

    /// <summary>Si el error (o alguno de los que lleva dentro) es "otra tabla todavía apunta a este registro".</summary>
    private static bool EsLlaveForanea(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation })
                return true;
        return false;
    }

    public static UsuarioDto ADto(Usuario u) => new(u.Id, u.Nombre, u.NombreUsuario, u.Rol, u.Activo, u.DebeCambiarClave, u.Permisos);
}
