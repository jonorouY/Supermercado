using Supermercado.Contratos.Usuarios;

namespace Supermercado.Movil.Servicios;

internal static class AccesoMovil
{
    public static string? MotivoSinAcceso(UsuarioDto usuario) => usuario.DebeCambiarClave
        ? "Debe cambiar su contraseña antes de usar la app. Hágalo al ingresar en una caja."
        : null;

    public static bool PuedeVerReportes(UsuarioDto usuario) => usuario.Puede(Permiso.Reportes);

    public static bool PuedeRecibirMercancia(UsuarioDto usuario) => usuario.Puede(Permiso.Productos);

    public static bool PuedeEditarProductos(UsuarioDto usuario) => usuario.Puede(Permiso.Productos);
}
