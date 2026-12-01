using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public class DescuentosTests
{
    // ───────────────────────────── Cálculo ─────────────────────────────

    [Theory]
    [InlineData(3_000, TipoDescuento.Porcentaje, 10, 300)]
    [InlineData(2_999, TipoDescuento.Porcentaje, 10, 300)]    // 299,9 se redondea a pesos
    [InlineData(1_000, TipoDescuento.Porcentaje, 100, 1_000)]
    [InlineData(1_000, TipoDescuento.Valor, 250, 250)]
    [InlineData(1_000, TipoDescuento.Valor, 5_000, 1_000)]    // nunca más de lo que vale la línea
    public void CalcularDescuento_da_pesos_redondeados(decimal valorLinea, TipoDescuento tipo, decimal valor, decimal esperado) =>
        Assert.Equal(esperado, CalculadoraVenta.CalcularDescuento(valorLinea, new DescuentoDto(tipo, valor)));

    [Fact]
    public void Sin_descuento_no_se_descuenta_nada() =>
        Assert.Equal(0m, CalculadoraVenta.CalcularDescuento(1_000m, null));

    [Fact]
    public void El_IVA_se_saca_de_lo_que_queda_despues_del_descuento()
    {
        // 3 × $1.000 = $3.000, menos $300 = $2.700 con IVA 19 % incluido.
        var valores = CalculadoraVenta.CalcularLinea(1_000m, 3m, 19m, descuento: 300m);

        Assert.Equal(2_700m, valores.Total);
        Assert.Equal(2_268.91m, valores.Base);
        Assert.Equal(431.09m, valores.Iva);
    }

    [Fact]
    public void PorcentajeDescontado_sirve_para_revisar_el_tope()
    {
        Assert.Equal(25m, CalculadoraVenta.PorcentajeDescontado(2_000m, 500m));
        Assert.Equal(0m, CalculadoraVenta.PorcentajeDescontado(0m, 0m));
    }

    // ───────────────────────────── Validación ─────────────────────────────

    [Theory]
    [InlineData(TipoDescuento.Porcentaje, 0)]
    [InlineData(TipoDescuento.Porcentaje, 100.5)]
    [InlineData(TipoDescuento.Porcentaje, 10.555)]
    [InlineData(TipoDescuento.Valor, 0)]
    [InlineData(TipoDescuento.Valor, -100)]
    [InlineData(TipoDescuento.Valor, 100.5)]                  // sin centavos
    public void Descuentos_que_no_tienen_sentido_se_rechazan(TipoDescuento tipo, decimal valor) =>
        Assert.NotNull(new DescuentoDto(tipo, valor).Revisar());

    [Theory]
    [InlineData(TipoDescuento.Porcentaje, 12.5)]
    [InlineData(TipoDescuento.Porcentaje, 100)]
    [InlineData(TipoDescuento.Valor, 2_000)]
    public void Descuentos_validos_pasan(TipoDescuento tipo, decimal valor) =>
        Assert.Null(new DescuentoDto(tipo, valor).Revisar());

    [Fact]
    public void La_venta_no_pasa_si_una_linea_tiene_un_descuento_invalido()
    {
        var venta = new RegistrarVentaDto(Guid.NewGuid(), 1,
            [new LineaVentaDto(1, 1m, new DescuentoDto(TipoDescuento.Porcentaje, 150m))],
            [new PagoDto(MetodoPago.Efectivo, 1_000m)], 1_000m);
        Assert.Contains(nameof(RegistrarVentaDto.Lineas), venta.Validar().Keys);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(10.123)]
    public void El_tope_del_cajero_debe_estar_entre_0_y_100(decimal tope) =>
        Assert.Contains(nameof(DatosNegocioDto.DescuentoMaximoCajero),
            new DatosNegocioDto("Tienda", DescuentoMaximoCajero: tope).Validar().Keys);

    [Fact]
    public void El_tope_por_defecto_es_10_y_se_conserva_al_limpiar()
    {
        Assert.Equal(10m, new DatosNegocioDto("Tienda").DescuentoMaximoCajero);
        Assert.Equal(0m, new DatosNegocioDto(" Tienda ", DescuentoMaximoCajero: 0m).Limpio().DescuentoMaximoCajero);
    }

    // ───────────────────────────── Tiquete ─────────────────────────────

    private static VentaDto VentaConDescuentos() => new(
        Id: 1, FechaHora: new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(-5)), NumeroCaja: 1,
        Subtotal: 2_899.16m, TotalIva: 550.84m, Total: 3_450m, MetodoPago: MetodoPago.Efectivo,
        Recibido: 3_450m, Cambio: 0m,
        Pagos: [new PagoDto(MetodoPago.Efectivo, 3_450m)],
        Lineas:
        [
            new DetalleVentaDto(1, "1", "Arroz", 3m, 1_000m, 19m, 2_268.91m, 431.09m, 2_700m, 300m, 10m),
            new DetalleVentaDto(2, "2", "Leche", 1m, 1_000m, 19m, 630.25m, 119.75m, 750m, 250m),
        ],
        DesgloseIva: [new ResumenIvaDto(19m, 2_899.16m, 550.84m, 3_450m)]);

    [Theory]
    [InlineData(DisenoTiquete.ColumnasPapel58)]
    [InlineData(DisenoTiquete.ColumnasPapel80)]
    public void El_tiquete_muestra_cada_descuento_y_lo_que_ahorro(int columnas)
    {
        var lineas = DisenoTiquete.Venta(new DatosNegocioDto("Tienda"), VentaConDescuentos(), null, columnas);
        var textos = lineas.Select(l => l.Texto).ToList();

        // El producto sale con lo que valía antes; debajo, el descuento.
        Assert.Contains(textos, t => t.Contains("3 x") && t.Contains("3.000"));
        Assert.Contains(textos, t => t.Contains("Descuento 10%") && t.Contains("-$") && t.Contains("300"));
        Assert.Contains(textos, t => t.TrimStart().StartsWith("Descuento ") && t.Contains("250") && !t.Contains('%'));
        Assert.Contains(textos, t => t.StartsWith("Usted ahorró") && t.Contains("550"));
        Assert.All(lineas, l => Assert.True(l.Texto.Length <= (l.Grande ? columnas / 2 : columnas), l.Texto));
    }

    [Fact]
    public void Sin_descuentos_el_tiquete_no_cambia()
    {
        var venta = VentaConDescuentos() with
        {
            Lineas = [new DetalleVentaDto(1, "1", "Arroz", 1m, 1_000m, 19m, 840.34m, 159.66m, 1_000m)],
        };
        var textos = DisenoTiquete.Venta(new DatosNegocioDto("Tienda"), venta, null, 32).Select(l => l.Texto).ToList();
        Assert.DoesNotContain(textos, t => t.Contains("Descuento") || t.Contains("ahorró"));
    }
}
