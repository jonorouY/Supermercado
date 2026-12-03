using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Tests;

public sealed class AccesoMovilTests
{
    [Theory]
    [InlineData(Rol.Cajero, Permiso.Ninguno, false)]
    [InlineData(Rol.Cajero, Permiso.Productos, false)]
    [InlineData(Rol.Cajero, Permiso.Reportes, true)]
    [InlineData(Rol.Administrador, Permiso.Ninguno, true)]
    public void El_permiso_solo_controla_los_reportes(Rol rol, Permiso permisos, bool veReportes)
    {
        var usuario = new UsuarioDto(1, "Usuario", "usuario", rol, true, false, permisos);

        Assert.Null(AccesoMovil.MotivoSinAcceso(usuario));
        Assert.Equal(veReportes, AccesoMovil.PuedeVerReportes(usuario));
    }

    [Fact]
    public void El_cambio_obligatorio_de_clave_sigue_bloqueando_la_entrada()
    {
        var usuario = new UsuarioDto(1, "Usuario", "usuario", Rol.Cajero, true, true, Permiso.Reportes);

        Assert.Contains("cambiar su contraseña", AccesoMovil.MotivoSinAcceso(usuario));
    }
}
