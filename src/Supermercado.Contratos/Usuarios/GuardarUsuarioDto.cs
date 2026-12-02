namespace Supermercado.Contratos.Usuarios;

/// <summary>Datos para crear o modificar un usuario (lo hace un administrador).</summary>
/// <param name="Clave">
/// Al crear: obligatoria. Al modificar: déjela vacía para no cambiarla, o escriba una nueva
/// (por ejemplo, si el cajero la olvidó).
/// </param>
/// <param name="DebeCambiarClave">Ya no se usa: el usuario se queda con la contraseña que le pone el administrador.</param>
/// <param name="Permisos">Tareas de administrador para un cajero (a un administrador no le hacen falta).</param>
public sealed record GuardarUsuarioDto(
    string Nombre,
    string NombreUsuario,
    Rol Rol,
    bool Activo = true,
    string? Clave = null,
    bool DebeCambiarClave = false,
    Permiso Permisos = Permiso.Ninguno)
{
    public const int MaximoNombre = 100;
    public const int MaximoNombreUsuario = 30;

    public Dictionary<string, string[]> Validar(bool esNuevo)
    {
        var errores = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(Nombre))
            errores[nameof(Nombre)] = ["Escriba el nombre de la persona."];
        else if (Nombre.Trim().Length > MaximoNombre)
            errores[nameof(Nombre)] = [$"El nombre no puede tener más de {MaximoNombre} caracteres."];

        var usuario = Claves.NormalizarUsuario(NombreUsuario);
        if (usuario.Length == 0)
            errores[nameof(NombreUsuario)] = ["Escriba el usuario con el que va a ingresar (por ejemplo: ana)."];
        else if (usuario.Length > MaximoNombreUsuario)
            errores[nameof(NombreUsuario)] = [$"El usuario no puede tener más de {MaximoNombreUsuario} caracteres."];
        else if (usuario.Any(char.IsWhiteSpace))
            errores[nameof(NombreUsuario)] = ["El usuario no puede tener espacios. Ejemplo: ana o ana.perez"];

        if (!Enum.IsDefined(Rol))
            errores[nameof(Rol)] = ["Escoja el rol del usuario."];

        if (esNuevo || !string.IsNullOrEmpty(Clave))
        {
            var error = Claves.Revisar(Clave, Rol);
            if (error is not null)
                errores[nameof(Clave)] = [error];
        }

        return errores;
    }
}
