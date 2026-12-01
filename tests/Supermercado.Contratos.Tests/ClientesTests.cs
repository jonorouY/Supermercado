using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public class ClientesTests
{
    [Theory]
    [InlineData(TipoDocumento.CedulaCiudadania, "1.020.304", true)]
    [InlineData(TipoDocumento.Nit, "900.123.456-7", true)]
    [InlineData(TipoDocumento.Pasaporte, "AB123456", true)]
    [InlineData(TipoDocumento.CedulaCiudadania, "12AB", false)] // letras solo en pasaporte
    [InlineData(TipoDocumento.CedulaCiudadania, "   ", false)]
    [InlineData(TipoDocumento.CedulaCiudadania, "123456789012345678901", false)] // muy largo
    public void Valida_el_documento(TipoDocumento tipo, string numero, bool valido)
    {
        var errores = new GuardarClienteDto(tipo, numero, "Nombre").Validar();
        Assert.Equal(valido, !errores.ContainsKey(nameof(GuardarClienteDto.NumeroDocumento)));
    }

    [Theory]
    [InlineData("sin-arroba.com")]
    [InlineData("con espacio@correo.com")]
    public void Correo_no_valido(string correo) =>
        Assert.Contains(nameof(GuardarClienteDto.Correo),
            new GuardarClienteDto(TipoDocumento.CedulaCiudadania, "123", "Ana", Correo: correo).Validar().Keys);

    [Fact]
    public void Limpio_quita_puntos_y_espacios_sobrantes()
    {
        var limpio = new GuardarClienteDto(TipoDocumento.Nit, " 900.123.456-7 ", "  Tienda   La  Esquina ", " ", " A@B.CO ").Limpio();

        Assert.Equal("900123456-7", limpio.NumeroDocumento);
        Assert.Equal("Tienda La Esquina", limpio.Nombre);
        Assert.Null(limpio.Telefono);
        Assert.Equal("a@b.co", limpio.Correo);
    }

    [Fact]
    public void El_tiquete_muestra_el_cliente()
    {
        var venta = new VentaDto(1, DateTimeOffset.Now, 1, 840.34m, 159.66m, 1_000m, MetodoPago.Efectivo, 1_000m, 0m,
            [new PagoDto(MetodoPago.Efectivo, 1_000m)],
            [new DetalleVentaDto(1, "1", "Arroz", 1m, 1_000m, 19m, 840.34m, 159.66m, 1_000m)],
            [new ResumenIvaDto(19m, 840.34m, 159.66m, 1_000m)],
            Cliente: new ClienteVentaDto(5, TipoDocumento.CedulaCiudadania, "1020304", "Ana María Pérez"));

        var textos = DisenoTiquete.Venta(new DatosNegocioDto("Tienda"), venta, "Cajero", 32).Select(l => l.Texto).ToList();

        Assert.Contains("Cliente: Ana María Pérez", textos);
        Assert.Contains("CC 1020304", textos);
    }
}
