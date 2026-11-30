namespace Supermercado.Contratos.Usuarios;

/// <summary>Un usuario del programa, como lo devuelve el servidor (nunca incluye la contraseña).</summary>
/// <param name="DebeCambiarClave">True si el usuario tiene una contraseña temporal y debe cambiarla al ingresar.</param>
public sealed record UsuarioDto(
    int Id,
    string Nombre,
    string NombreUsuario,
    Rol Rol,
    bool Activo,
    bool DebeCambiarClave);
