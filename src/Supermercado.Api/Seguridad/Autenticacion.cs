using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Supermercado.Api.Datos;
using Supermercado.Contratos.Usuarios;

namespace Supermercado.Api.Seguridad;

/// <summary>
/// Revisa en cada petición el encabezado "Authorization: Bearer TOKEN": busca la sesión en la base de
/// datos y, si es válida y el usuario sigue activo, deja saber al resto del servidor quién es.
/// </summary>
public sealed class ManejadorSesion(
    IOptionsMonitor<AuthenticationSchemeOptions> opciones,
    ILoggerFactory logger,
    UrlEncoder encoder,
    PosDbContext db,
    TimeProvider reloj)
    : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
{
    public const string Esquema = "SesionCaja";

    /// <summary>La sesión vence si la caja no se usa durante este tiempo.</summary>
    public static readonly TimeSpan Duracion = TimeSpan.FromHours(16);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var encabezado = Request.Headers.Authorization.ToString();
        if (!encabezado.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var token = encabezado["Bearer ".Length..].Trim();
        if (token.Length == 0 || token.Length > 200)
            return AuthenticateResult.Fail("Token no válido.");

        var huella = Tokens.Huella(token);
        var ahora = reloj.GetUtcNow();
        var sesion = await db.Sesiones
            .Include(s => s.Usuario)
            .FirstOrDefaultAsync(s => s.TokenHash == huella, Context.RequestAborted);

        if (sesion?.Usuario is not { Activo: true } usuario || sesion.ExpiraEl <= ahora)
            return AuthenticateResult.Fail("La sesión no existe o ya venció.");

        // Alarga la sesión mientras se use (solo escribe en la base de datos cada cierto tiempo).
        if (sesion.ExpiraEl - ahora < Duracion - TimeSpan.FromMinutes(30))
        {
            sesion.ExpiraEl = ahora + Duracion;
            await db.SaveChangesAsync(Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
            new(ClaimTypes.Name, usuario.NombreUsuario),
            new(ClaimTypes.GivenName, usuario.Nombre),
            new(ClaimTypes.Role, usuario.Rol.ToString()),
            new(Reclamos.Sesion, sesion.Id.ToString()),
            new(Reclamos.Permisos, ((int)usuario.Permisos).ToString()),
        };
        if (usuario.DebeCambiarClave)
            claims.Add(new Claim(Reclamos.DebeCambiarClave, "1"));

        var identidad = new ClaimsIdentity(claims, Esquema);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Esquema));
    }
}

public static class Reclamos
{
    public const string Sesion = "sesion";
    public const string DebeCambiarClave = "debe_cambiar_clave";
    public const string Permisos = "permisos";
}

/// <summary>Reglas de quién puede hacer qué.</summary>
public static class Politicas
{
    /// <summary>Cualquier usuario que ingresó, aunque tenga pendiente cambiar la contraseña.</summary>
    public const string SoloSesion = "SoloSesion";

    /// <summary>Solo administradores.</summary>
    public const string Administrador = "Administrador";

    /// <summary>Nombre de la política de un permiso (administradores, o cajeros con ese permiso).</summary>
    public static string Con(Permiso permiso) => "Permiso." + permiso;

    public static IServiceCollection AddSeguridad(this IServiceCollection servicios)
    {
        servicios.AddAuthentication(ManejadorSesion.Esquema)
            .AddScheme<AuthenticationSchemeOptions, ManejadorSesion>(ManejadorSesion.Esquema, null);

        servicios.AddAuthorizationBuilder()
            // Lo normal (.RequireAuthorization()): haber ingresado y no tener una contraseña temporal pendiente.
            .SetDefaultPolicy(new AuthorizationPolicyBuilder(ManejadorSesion.Esquema)
                .RequireAuthenticatedUser()
                .RequireAssertion(c => !c.User.HasClaim(r => r.Type == Reclamos.DebeCambiarClave))
                .Build())
            .AddPolicy(SoloSesion, p => p.AddAuthenticationSchemes(ManejadorSesion.Esquema).RequireAuthenticatedUser())
            .AddPolicy(Administrador, p => p
                .AddAuthenticationSchemes(ManejadorSesion.Esquema)
                .RequireAuthenticatedUser()
                .RequireAssertion(c => !c.User.HasClaim(r => r.Type == Reclamos.DebeCambiarClave))
                .RequireRole(nameof(Rol.Administrador)));

        // Una política por permiso: administradores, o cajeros a los que se les dio ese permiso.
        foreach (var (permiso, _, _) in Contratos.Usuarios.Permisos.Todos)
            servicios.AddAuthorizationBuilder().AddPolicy(Politicas.Con(permiso), p => p
                .AddAuthenticationSchemes(ManejadorSesion.Esquema)
                .RequireAuthenticatedUser()
                .RequireAssertion(c => !c.User.HasClaim(r => r.Type == Reclamos.DebeCambiarClave) && c.User.Puede(permiso)));

        return servicios;
    }
}

public static class UsuarioActualExtensions
{
    public static int UsuarioId(this ClaimsPrincipal usuario) =>
        int.Parse(usuario.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("No hay usuario."));

    public static long SesionId(this ClaimsPrincipal usuario) =>
        long.Parse(usuario.FindFirstValue(Reclamos.Sesion) ?? throw new InvalidOperationException("No hay sesión."));

    public static bool EsAdministrador(this ClaimsPrincipal usuario) => usuario.IsInRole(nameof(Rol.Administrador));

    /// <summary>True si es administrador o es un cajero al que se le dio ese permiso.</summary>
    public static bool Puede(this ClaimsPrincipal usuario, Permiso permiso) =>
        usuario.EsAdministrador()
        || (int.TryParse(usuario.FindFirstValue(Reclamos.Permisos), out var bits) && ((Permiso)bits & permiso) == permiso);
}
