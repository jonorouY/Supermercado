namespace Supermercado.Contratos.Usuarios;

/// <summary>Lo que envía la caja para ingresar.</summary>
public sealed record IniciarSesionDto(string NombreUsuario, string Clave, int NumeroCaja);

/// <summary>
/// Respuesta al ingresar. La caja envía el <paramref name="Token"/> en cada petición
/// (encabezado "Authorization: Bearer ...") para que el servidor sepa quién es.
/// </summary>
public sealed record SesionDto(string Token, DateTimeOffset ExpiraEl, UsuarioDto Usuario);

/// <summary>Le dice a la caja si ya hay usuarios o si hay que crear el primer administrador.</summary>
public sealed record EstadoSesionDto(bool HayUsuarios);

/// <summary>El primer administrador, que se crea la primera vez que se abre el programa.</summary>
public sealed record CrearAdministradorInicialDto(string Nombre, string NombreUsuario, string Clave)
{
    public Dictionary<string, string[]> Validar() =>
        new GuardarUsuarioDto(Nombre, NombreUsuario, Rol.Administrador, true, Clave).Validar(esNuevo: true);
}

/// <summary>Para que un usuario cambie su propia contraseña.</summary>
public sealed record CambiarClaveDto(string ClaveActual, string ClaveNueva);
