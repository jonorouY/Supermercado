using Supermercado.Contratos.Productos;

namespace Supermercado.Contratos.Tests;

public class GuardarProductoDtoTests
{
    private static GuardarProductoDto Valido() => new("7702001000011", "Arroz 500 g", 2800m, 2100m, 5m, 24m);

    [Fact]
    public void Producto_correcto_no_tiene_errores() => Assert.Empty(Valido().Validar());

    [Fact]
    public void Inventario_negativo_se_permite() => Assert.Empty((Valido() with { Stock = -3m }).Validar());

    [Theory]
    [InlineData("", "Arroz", "CodigoBarras")]
    [InlineData("   ", "Arroz", "CodigoBarras")]
    [InlineData("123", "", "Nombre")]
    public void Campos_obligatorios(string codigo, string nombre, string campo)
    {
        var errores = (Valido() with { CodigoBarras = codigo, Nombre = nombre }).Validar();
        Assert.True(errores.ContainsKey(campo));
    }

    [Fact]
    public void Codigo_muy_largo_es_error() =>
        Assert.True((Valido() with { CodigoBarras = new string('1', 51) }).Validar().ContainsKey("CodigoBarras"));

    [Fact]
    public void Precio_negativo_es_error() =>
        Assert.True((Valido() with { PrecioVenta = -1m }).Validar().ContainsKey("PrecioVenta"));

    [Fact]
    public void Precio_cero_es_error() =>
        Assert.True((Valido() with { PrecioVenta = 0m }).Validar().ContainsKey("PrecioVenta"));

    [Fact]
    public void Un_producto_viejo_en_cero_se_puede_guardar_sin_cambiarle_el_precio()
    {
        Assert.False((Valido() with { PrecioVenta = 0m }).Validar(precioAnterior: 0m).ContainsKey("PrecioVenta"));
        // Pero no se puede bajar a $0 un producto que tenía precio.
        Assert.True((Valido() with { PrecioVenta = 0m }).Validar(precioAnterior: 2_800m).ContainsKey("PrecioVenta"));
    }

    [Fact]
    public void Precio_exagerado_es_error() =>
        Assert.True((Valido() with { PrecioVenta = GuardarProductoDto.MaximoPrecio + 1 }).Validar().ContainsKey("PrecioVenta"));

    [Fact]
    public void Costo_exagerado_es_error() =>
        Assert.True((Valido() with { Costo = GuardarProductoDto.MaximoPrecio + 1 }).Validar().ContainsKey("Costo"));

    [Theory]
    [InlineData(10_000_000)]
    [InlineData(-10_000_000)]
    [InlineData(1.2345)]
    public void Stock_fuera_de_rango_o_con_muchos_decimales_es_error(decimal stock) =>
        Assert.True((Valido() with { Stock = stock }).Validar().ContainsKey("Stock"));

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Iva_fuera_de_rango_es_error(decimal iva) =>
        Assert.True((Valido() with { PorcentajeIva = iva }).Validar().ContainsKey("PorcentajeIva"));
}
