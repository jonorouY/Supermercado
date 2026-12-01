using Supermercado.Contratos.Productos;

namespace Supermercado.Contratos.Tests;

public class CodigoBalanzaTests
{
    private static readonly FormatoBalanza Comun = FormatoBalanza.PorDefecto; // 2 | 5 código | 1 relleno | 5 peso | control

    [Theory]
    // 2 00001 0 00755 4  → producto 1, 0,755 kg (dígito de control calculado a mano: suma 46 → 4)
    [InlineData("2000010007554", "1", 0.755)]
    // 2 00002 0 01500 6  → producto 2, 1,5 kg (suma 24 → 6)
    [InlineData("2000020015006", "2", 1.5)]
    public void Lee_el_producto_y_el_peso(string codigo, string producto, decimal peso)
    {
        var lectura = CodigoBalanza.Interpretar(codigo, Comun, out var error);

        Assert.Null(error);
        Assert.Equal(new LecturaBalanza(producto, peso), lectura);
    }

    [Theory]
    [InlineData("7702001000011")] // código normal de un producto (no empieza por 2)
    [InlineData("200001000755")]  // 12 dígitos
    [InlineData("2000010A07554")] // letras
    [InlineData("")]
    public void Lo_que_no_es_de_balanza_devuelve_null_sin_error(string codigo)
    {
        Assert.Null(CodigoBalanza.Interpretar(codigo, Comun, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Un_digito_de_control_malo_es_un_error_de_lectura()
    {
        Assert.Null(CodigoBalanza.Interpretar("2000010007555", Comun, out var error));
        Assert.Contains("se leyó mal", error);
    }

    [Fact]
    public void Peso_cero_es_un_error()
    {
        // 2 00001 0 00000 → suma 2 + 3 = 5 → control 5
        Assert.Null(CodigoBalanza.Interpretar("2000010000005", Comun, out var error));
        Assert.Contains("peso cero", error);
    }

    [Fact]
    public void Otro_formato_prefijo_29_codigo_4_peso_6()
    {
        // 29 0001 000755 → 2+27+0+0+0+3+0+0+0+21+5+15 = 73 → control 7
        var formato = new FormatoBalanza("29", 4, 6, 3);
        Assert.Equal(new LecturaBalanza("1", 0.755m), CodigoBalanza.Interpretar("2900010007557", formato, out _));
    }

    [Fact]
    public void Digito_de_control_de_un_EAN_real() =>
        Assert.True(CodigoBalanza.DigitoControlValido("4006381333931"));

    [Theory]
    [InlineData("00001", "1")]
    [InlineData(" 12 ", "12")]
    [InlineData("000", "0")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalizar_quita_ceros_a_la_izquierda(string? codigo, string? esperado) =>
        Assert.Equal(esperado, CodigoBalanza.Normalizar(codigo));

    [Theory]
    [InlineData("12a")]
    [InlineData("1234567")]
    [InlineData("0")]
    public void Codigos_de_balanza_no_validos(string codigo) =>
        Assert.NotNull(CodigoBalanza.Revisar(codigo));

    [Theory]
    [InlineData("1")]
    [InlineData("000123")]
    [InlineData("")]
    public void Codigos_de_balanza_validos_o_vacios(string codigo) =>
        Assert.Null(CodigoBalanza.Revisar(codigo));

    [Fact]
    public void El_formato_debe_caber_en_13_digitos()
    {
        Assert.Empty(FormatoBalanza.PorDefecto.Validar());
        Assert.NotEmpty(new FormatoBalanza("299", 6, 6, 3).Validar());
        Assert.NotEmpty(new FormatoBalanza("2a", 5, 5, 3).Validar());
        Assert.NotEmpty(new FormatoBalanza("2", 5, 5, 5).Validar());
    }
}
