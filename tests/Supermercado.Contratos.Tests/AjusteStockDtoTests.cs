using Supermercado.Contratos.Productos;

namespace Supermercado.Contratos.Tests;

public class AjusteStockDtoTests
{
    [Theory]
    [InlineData(12, TipoMovimiento.Compra)]
    [InlineData(-2, TipoMovimiento.Ajuste)]
    [InlineData(0.125, TipoMovimiento.Ajuste)]
    public void Ajustes_correctos_no_tienen_errores(decimal cantidad, TipoMovimiento tipo) =>
        Assert.Empty(new AjusteStockDto(cantidad, tipo, "Conteo").Validar());

    [Fact]
    public void Cantidad_cero_es_error() =>
        Assert.True(new AjusteStockDto(0m).Validar().ContainsKey("Cantidad"));

    [Theory]
    [InlineData(1.2345)]
    [InlineData(10_000_000)]
    public void Cantidad_con_muchos_decimales_o_muy_grande_es_error(decimal cantidad) =>
        Assert.True(new AjusteStockDto(cantidad).Validar().ContainsKey("Cantidad"));

    [Fact]
    public void Compra_negativa_es_error() =>
        Assert.True(new AjusteStockDto(-5m, TipoMovimiento.Compra).Validar().ContainsKey("Cantidad"));

    [Theory]
    [InlineData(TipoMovimiento.Venta)]
    [InlineData(TipoMovimiento.InventarioInicial)]
    public void Ventas_e_inventario_inicial_no_se_registran_a_mano(TipoMovimiento tipo) =>
        Assert.True(new AjusteStockDto(1m, tipo).Validar().ContainsKey("Tipo"));

    [Fact]
    public void Nota_muy_larga_es_error() =>
        Assert.True(new AjusteStockDto(1m, Nota: new string('x', AjusteStockDto.MaximoNota + 1)).Validar().ContainsKey("Nota"));

    [Fact]
    public void Stock_anterior_absurdo_es_error_al_guardar_producto() =>
        Assert.True(new GuardarProductoDto("1", "A", 1m, 1m, 0m, 1m, StockAnterior: decimal.MaxValue / 2).Validar()
            .ContainsKey("StockAnterior"));
}
