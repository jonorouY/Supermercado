namespace Supermercado.Contratos.Usuarios;

/// <summary>Reglas para las contraseñas, las mismas en la caja y en el servidor.</summary>
public static class Claves
{
    /// <summary>Los cajeros pueden usar un PIN corto (4 números) para ingresar rápido.</summary>
    public const int MinimoCajero = 4;

    /// <summary>El administrador puede cambiar precios y usuarios: su contraseña debe ser más larga.</summary>
    public const int MinimoAdministrador = 6;

    public const int Maximo = 100;

    public static int Minimo(Rol rol) => rol == Rol.Administrador ? MinimoAdministrador : MinimoCajero;

    /// <summary>Devuelve el error de la contraseña, o null si sirve.</summary>
    public static string? Revisar(string? clave, Rol rol)
    {
        if (string.IsNullOrEmpty(clave))
            return "Escriba la contraseña.";
        if (clave.Length < Minimo(rol))
            return rol == Rol.Administrador
                ? $"La contraseña de un administrador debe tener mínimo {MinimoAdministrador} caracteres."
                : $"La contraseña debe tener mínimo {MinimoCajero} caracteres (puede ser un PIN de {MinimoCajero} números).";
        if (clave.Length > Maximo)
            return $"La contraseña no puede tener más de {Maximo} caracteres.";
        if (clave.Trim().Length != clave.Length)
            return "La contraseña no puede empezar ni terminar con espacios.";
        return null;
    }

    /// <summary>Nombres de usuario sin mayúsculas ni espacios a los lados: "Ana " y "ana" son el mismo.</summary>
    public static string NormalizarUsuario(string? nombreUsuario) => (nombreUsuario ?? "").Trim().ToLowerInvariant();
}
