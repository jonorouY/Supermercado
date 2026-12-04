using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Tests;

public sealed class AccesoMovilTests
{
    [Theory]
    [InlineData(Rol.Cajero, Permiso.Ninguno, false, false)]
    [InlineData(Rol.Cajero, Permiso.Productos, false, true)]
    [InlineData(Rol.Cajero, Permiso.Reportes, true, false)]
    [InlineData(Rol.Administrador, Permiso.Ninguno, true, true)]
    public void Reportes_y_edicion_de_productos_tienen_permisos_independientes(Rol rol, Permiso permisos, bool veReportes,
        bool editaProductos)
    {
        var usuario = new UsuarioDto(1, "Usuario", "usuario", rol, true, false, permisos);

        Assert.Null(AccesoMovil.MotivoSinAcceso(usuario));
        Assert.Equal(veReportes, AccesoMovil.PuedeVerReportes(usuario));
        Assert.Equal(editaProductos, AccesoMovil.PuedeEditarProductos(usuario));
    }

    [Fact]
    public void El_cambio_obligatorio_de_clave_sigue_bloqueando_la_entrada()
    {
        var usuario = new UsuarioDto(1, "Usuario", "usuario", Rol.Cajero, true, true, Permiso.Reportes);

        Assert.Contains("cambiar su contraseña", AccesoMovil.MotivoSinAcceso(usuario));
    }
}
