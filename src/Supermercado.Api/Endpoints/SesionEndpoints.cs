using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Supermercado.Api.Datos;
using Supermercado.Api.Dominio;
using Supermercado.Api.Seguridad;
using Supermercado.Contratos;
using Supermercado.Contratos.Usuarios;

namespace Supermercado.Api.Endpoints;

/// <summary>Ingresar, salir, cambiar la contraseña y crear el primer administrador.</summary>
public static class SesionEndpoints
{
    /// <summary>Contraseñas equivocadas seguidas antes de bloquear el usuario.</summary>
    private const int MaximoIntentos = 5;

    private static readonly TimeSpan TiempoBloqueo = TimeSpan.FromMinutes(5);

    private const string MensajeIncorrecto = "Usuario o contraseña incorrectos.";

    public static void MapSesion(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup(Rutas.Sesion).WithTags("Sesión");

        grupo.MapGet("/estado", Estado).AllowAnonymous();
        grupo.MapPost("/administrador-inicial", CrearAdministradorInicial).AllowAnonymous();
        grupo.MapPost("/", Ingresar).AllowAnonymous();
        grupo.MapGet("/", Actual).RequireAuthorization(Politicas.SoloSesion);
        grupo.MapDelete("/", Salir).RequireAuthorization(Politicas.SoloSesion);
        grupo.MapPost("/cambiar-clave", CambiarClave).RequireAuthorization(Politicas.SoloSesion);
    }

    private static async Task<IResult> Estado(PosDbContext db, CancellationToken ct) =>
        Results.Ok(new EstadoSesionDto(await db.Usuarios.AnyAsync(ct)));

    /// <summary>
    /// Crea el primer administrador. Solo funciona si todavía no hay ningún usuario, y solo desde
    /// el mismo PC donde corre el servidor (para que nadie en la red se adelante a crearlo).
    /// </summary>
    private static async Task<IResult> CrearAdministradorInicial(CrearAdministradorInicialDto datos, HttpContext http,
        PosDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (http.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
        {
            return Results.Problem(
                title: "Hágalo en el PC principal",
                detail: "El primer administrador solo se puede crear desde la caja del PC principal (donde está el servidor).",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var errores = datos.Validar();
        if (errores.Count > 0)
            return Results.ValidationProblem(errores);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        // Candado para que dos cajas no creen el "primer" administrador al mismo tiempo.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7001)", ct);

        if (await db.Usuarios.AnyAsync(ct))
        {
            return Results.Problem(
                title: "Ya hay usuarios",
                detail: "El administrador inicial ya fue creado. Ingrese con su usuario y contraseña.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var ahora = reloj.GetUtcNow();
        var usuario = new Usuario
        {
            Nombre = datos.Nombre.Trim(),
            NombreUsuario = Claves.NormalizarUsuario(datos.NombreUsuario),
            ClaveHash = HashClaves.Crear(datos.Clave),
            Rol = Rol.Administrador,
            Activo = true,
            DebeCambiarClave = false,
            CreadoEl = ahora,
            ActualizadoEl = ahora,
        };
        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);

        var sesion = await CrearSesionAsync(db, usuario, numeroCaja: null, ahora, ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(sesion);
    }

    private static async Task<IResult> Ingresar(IniciarSesionDto datos, PosDbContext db, TimeProvider reloj,
        ILoggerFactory logs, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var nombreUsuario = Claves.NormalizarUsuario(datos.NombreUsuario);
        var usuario = nombreUsuario.Length == 0
            ? null
            : await db.Usuarios.FirstOrDefaultAsync(u => u.NombreUsuario == nombreUsuario, ct);

        if (usuario is null)
        {
            HashClaves.Verificar(datos.Clave ?? "", HashClaves.HuellaFalsa); // tarda lo mismo que uno real
            return Rechazado(MensajeIncorrecto);
        }

        if (usuario.BloqueadoHasta > ahora)
        {
            var minutos = (int)Math.Ceiling((usuario.BloqueadoHasta.Value - ahora).TotalMinutes);
            return Rechazado($"Usuario bloqueado por muchos intentos fallidos. Espere {minutos} minuto(s) e intente de nuevo.");
        }

        if (!HashClaves.Verificar(datos.Clave ?? "", usuario.ClaveHash))
        {
            usuario.IntentosFallidos++;
            if (usuario.IntentosFallidos >= MaximoIntentos)
            {
                usuario.IntentosFallidos = 0;
                usuario.BloqueadoHasta = ahora + TiempoBloqueo;
                logs.CreateLogger("Sesion").LogWarning("Usuario {Usuario} bloqueado por intentos fallidos (caja {Caja}).",
                    usuario.NombreUsuario, datos.NumeroCaja);
            }
            await db.SaveChangesAsync(ct);
            return Rechazado(MensajeIncorrecto);
        }

        if (!usuario.Activo)
            return Rechazado("Este usuario está desactivado. Hable con el administrador.");

        usuario.IntentosFallidos = 0;
        usuario.BloqueadoHasta = null;

        // Aprovecha para borrar sesiones vencidas.
        await db.Sesiones.Where(s => s.ExpiraEl < ahora).ExecuteDeleteAsync(ct);

        var sesion = await CrearSesionAsync(db, usuario, datos.NumeroCaja > 0 ? datos.NumeroCaja : null, ahora, ct);
        return Results.Ok(sesion);
    }

    private static async Task<IResult> Actual(ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo.UsuarioId(), ct);
        return Results.Ok(UsuariosEndpoints.ADto(usuario));
    }

    private static async Task<IResult> Salir(ClaimsPrincipal yo, PosDbContext db, CancellationToken ct)
    {
        var id = yo.SesionId();
        await db.Sesiones.Where(s => s.Id == id).ExecuteDeleteAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CambiarClave(CambiarClaveDto datos, ClaimsPrincipal yo, PosDbContext db,
        TimeProvider reloj, CancellationToken ct)
    {
        var usuario = await db.Usuarios.FirstAsync(u => u.Id == yo.UsuarioId(), ct);

        if (!HashClaves.Verificar(datos.ClaveActual ?? "", usuario.ClaveHash))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(CambiarClaveDto.ClaveActual)] = ["La contraseña actual no es correcta."],
            });

        var error = Claves.Revisar(datos.ClaveNueva, usuario.Rol);
        if (error is null && datos.ClaveNueva == datos.ClaveActual)
            error = "La contraseña nueva debe ser distinta a la actual.";
        if (error is not null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [nameof(CambiarClaveDto.ClaveNueva)] = [error] });

        usuario.ClaveHash = HashClaves.Crear(datos.ClaveNueva);
        usuario.DebeCambiarClave = false;
        usuario.ActualizadoEl = reloj.GetUtcNow();

        // Cierra las demás sesiones de este usuario (por si alguien más conocía la contraseña anterior).
        var sesionActual = yo.SesionId();
        await db.Sesiones.Where(s => s.UsuarioId == usuario.Id && s.Id != sesionActual).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);

        return Results.Ok(UsuariosEndpoints.ADto(usuario));
    }

    private static async Task<SesionDto> CrearSesionAsync(PosDbContext db, Usuario usuario, int? numeroCaja,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var token = Tokens.Nuevo();
        var sesion = new Sesion
        {
            TokenHash = Tokens.Huella(token),
            UsuarioId = usuario.Id,
            NumeroCaja = numeroCaja,
            CreadaEl = ahora,
            ExpiraEl = ahora + ManejadorSesion.Duracion,
        };
        db.Sesiones.Add(sesion);
        await db.SaveChangesAsync(ct);
        return new SesionDto(token, sesion.ExpiraEl, UsuariosEndpoints.ADto(usuario));
    }

    private static IResult Rechazado(string mensaje) =>
        Results.Problem(title: "No se pudo ingresar", detail: mensaje, statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>True si el error es por un valor repetido (índice único) en la base de datos.</summary>
    public static bool EsRepetido(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
