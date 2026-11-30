using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;

namespace Supermercado.Contratos.Tests;

public class UsuariosYTurnosTests
{
    [Theory]
    [InlineData("1234", Rol.Cajero, true)]
    [InlineData("123", Rol.Cajero, false)]
    [InlineData("1234", Rol.Administrador, false)]
    [InlineData("admin1", Rol.Administrador, true)]
    [InlineData(" 1234", Rol.Cajero, false)]
    [InlineData("", Rol.Cajero, false)]
    public void Reglas_de_contrasena(string clave, Rol rol, bool sirve) =>
        Assert.Equal(sirve, Claves.Revisar(clave, rol) is null);

    [Fact]
    public void Usuario_se_normaliza_sin_mayusculas_ni_espacios() =>
        Assert.Equal("ana", Claves.NormalizarUsuario("  Ana "));

    [Fact]
    public void Usuario_nuevo_necesita_contrasena()
    {
        var datos = new GuardarUsuarioDto("Ana Pérez", "ana", Rol.Cajero);
        Assert.True(datos.Validar(esNuevo: true).ContainsKey(nameof(datos.Clave)));
        Assert.Empty(datos.Validar(esNuevo: false)); // al modificar, vacía = no cambiarla
    }

    [Fact]
    public void Usuario_con_espacios_es_error() =>
        Assert.True(new GuardarUsuarioDto("Ana", "ana perez", Rol.Cajero, Clave: "1234").Validar(true).ContainsKey("NombreUsuario"));

    [Fact]
    public void Administrador_inicial_exige_contrasena_larga() =>
        Assert.True(new CrearAdministradorInicialDto("Juan", "juan", "1234").Validar().ContainsKey("Clave"));

    [Theory]
    [InlineData(100_000, 250_000, 350_000, 0)]
    [InlineData(100_000, 250_000, 349_000, -1_000)]
    [InlineData(0, 50_000, 52_000, 2_000)]
    public void Cuadre_de_caja(decimal baseInicial, decimal ventasEfectivo, decimal contado, decimal diferencia)
    {
        var esperado = CalculadoraCierre.EfectivoEsperado(baseInicial, ventasEfectivo);
        Assert.Equal(baseInicial + ventasEfectivo, esperado);
        Assert.Equal(diferencia, CalculadoraCierre.Diferencia(contado, esperado));
    }

    [Fact]
    public void Base_negativa_es_error() =>
        Assert.NotEmpty(new AbrirTurnoDto(1, -1).Validar());

    [Fact]
    public void Contado_negativo_es_error() =>
        Assert.NotEmpty(new CerrarTurnoDto(-5).Validar());
}
