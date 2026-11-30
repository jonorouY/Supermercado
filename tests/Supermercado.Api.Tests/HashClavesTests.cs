using Supermercado.Api.Seguridad;

namespace Supermercado.Api.Tests;

public class HashClavesTests
{
    [Fact]
    public void Contrasena_correcta_se_acepta()
    {
        var guardado = HashClaves.Crear("1234");
        Assert.True(HashClaves.Verificar("1234", guardado));
    }

    [Fact]
    public void Contrasena_equivocada_se_rechaza() =>
        Assert.False(HashClaves.Verificar("4321", HashClaves.Crear("1234")));

    [Fact]
    public void No_se_guarda_la_contrasena_y_cada_huella_es_distinta()
    {
        var a = HashClaves.Crear("secreta1");
        var b = HashClaves.Crear("secreta1");
        Assert.DoesNotContain("secreta1", a);
        Assert.NotEqual(a, b); // sal aleatoria
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto-cualquiera")]
    [InlineData("pbkdf2-sha256$abc$xx$yy")]
    public void Huella_danada_no_deja_ingresar(string guardado) =>
        Assert.False(HashClaves.Verificar("1234", guardado));

    [Fact]
    public void Token_se_guarda_como_huella()
    {
        var token = Tokens.Nuevo();
        Assert.True(token.Length >= 40);
        Assert.Equal(64, Tokens.Huella(token).Length);
        Assert.NotEqual(Tokens.Nuevo(), token);
    }
}
