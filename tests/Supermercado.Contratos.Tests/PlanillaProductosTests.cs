using Supermercado.Contratos.Productos;

namespace Supermercado.Contratos.Tests;

public class PlanillaProductosTests
{
    private static IReadOnlyList<string?> F(params string?[] celdas) => celdas;

    [Fact]
    public void Reconoce_las_columnas_en_cualquier_orden_y_con_o_sin_tildes()
    {
        var (filas, problemas) = PlanillaProductos.Interpretar(
            F("PRODUCTO", "Precio de venta", "Código de Barras", "% IVA", "Stock", "Stock mínimo", "Costo"),
            [F("Arroz Diana 500 g", "$ 2.800", "7702001000011", "0", "24", "6", "2100")]);

        Assert.Empty(problemas);
        var fila = Assert.Single(filas);
        Assert.Equal(2, fila.NumeroFila);
        Assert.Equal("7702001000011", fila.CodigoBarras);
        Assert.Equal("Arroz Diana 500 g", fila.Nombre);
        Assert.Equal(2800m, fila.PrecioVenta);
        Assert.Equal(2100m, fila.Costo);
        Assert.Equal(0m, fila.PorcentajeIva);
        Assert.Equal(24m, fila.Stock);
        Assert.Equal(6m, fila.StockMinimo);
        Assert.Null(fila.ErrorLectura);
    }

    [Fact]
    public void La_columna_informativa_del_stock_no_se_importa()
    {
        // Así sale el archivo de "Descargar mis productos".
        var (filas, problemas) = PlanillaProductos.Interpretar(
            F("Código", "Nombre", "Precio", "Costo", "IVA", "Mínimo", "Stock actual (no se importa)"),
            [F("770", "Arroz", "2800", "2100", "0", "6", "35")]);

        Assert.Empty(problemas);
        Assert.Null(filas[0].Stock);
        Assert.Equal(6m, filas[0].StockMinimo);
    }

    [Fact]
    public void Sin_columna_de_codigo_avisa()
    {
        var (filas, problemas) = PlanillaProductos.Interpretar(F("Nombre", "Precio"), [F("Arroz", "2800")]);
        Assert.Empty(filas);
        Assert.Contains(problemas, p => p.Contains("código"));
    }

    [Fact]
    public void Las_filas_vacias_se_saltan_y_las_celdas_vacias_quedan_null()
    {
        var (filas, _) = PlanillaProductos.Interpretar(F("Código", "Nombre", "Precio"),
            [F("1", "Uno", ""), F("", "", ""), F("3", null, "5000")]);

        Assert.Equal([2, 4], filas.Select(f => f.NumeroFila));
        Assert.Null(filas[0].PrecioVenta);  // vacío = no cambiar
        Assert.Null(filas[1].Nombre);
    }

    [Theory]
    [InlineData("2800", 2800)]
    [InlineData("2.800", 2800)]
    [InlineData("$ 2.800", 2800)]
    [InlineData("1.250.000", 1250000)]
    [InlineData("2800,5", 2800.5)]
    [InlineData("2800.50", 2800.5)] // Excel en inglés
    public void Lee_precios_como_en_Colombia(string texto, decimal esperado)
    {
        Assert.Equal(esperado, PlanillaProductos.LeerPrecio(texto, "precio", []));
    }

    [Theory]
    [InlineData("doce")]
    [InlineData("2.80.0")]
    [InlineData("-500")]
    public void Precio_malo_da_error(string texto)
    {
        var errores = new List<string>();
        Assert.Null(PlanillaProductos.LeerPrecio(texto, "precio", errores));
        Assert.NotEmpty(errores);
    }

    [Theory]
    [InlineData("19", 19)]
    [InlineData("19%", 19)]
    [InlineData("0,19", 19)] // celda de Excel con formato de porcentaje
    [InlineData("5", 5)]
    [InlineData("0", 0)]
    public void Lee_el_iva(string texto, decimal esperado)
    {
        Assert.Equal(esperado, PlanillaProductos.LeerIva(texto, []));
    }

    [Fact]
    public void Un_numero_malo_marca_la_fila_con_error()
    {
        var (filas, _) = PlanillaProductos.Interpretar(F("Código", "Nombre", "Precio", "Inventario"),
            [F("1", "Uno", "mil", "diez")]);
        Assert.Contains("precio", filas[0].ErrorLectura);
        Assert.Contains("inventario", filas[0].ErrorLectura);
    }
}
