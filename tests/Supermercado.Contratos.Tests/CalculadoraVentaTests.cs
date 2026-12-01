using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public class CalculadoraVentaTests
{
    [Fact]
    public void Producto_sin_iva_toda_la_venta_es_base()
    {
        var v = CalculadoraVenta.CalcularLinea(2800m, 2m, 0m);

        Assert.Equal(5600m, v.Total);
        Assert.Equal(5600m, v.Base);
        Assert.Equal(0m, v.Iva);
    }

    [Fact]
    public void Iva_19_se_saca_del_precio()
    {
        // 4.500 / 1,19 = 3.781,51 de base y 718,49 de IVA
        var v = CalculadoraVenta.CalcularLinea(4500m, 1m, 19m);

        Assert.Equal(4500m, v.Total);
        Assert.Equal(3781.51m, v.Base);
        Assert.Equal(718.49m, v.Iva);
    }

    [Fact]
    public void Iva_5_se_saca_del_precio()
    {
        var v = CalculadoraVenta.CalcularLinea(12900m, 1m, 5m);

        Assert.Equal(12285.71m, v.Base);
        Assert.Equal(614.29m, v.Iva);
    }

    [Fact]
    public void Producto_por_peso_se_redondea_a_pesos()
    {
        // 0,523 kg × 3.990 = 2.086,77 → 2.087
        var v = CalculadoraVenta.CalcularLinea(3990m, 0.523m, 0m);

        Assert.Equal(2087m, v.Total);
    }

    [Fact]
    public void Base_mas_iva_siempre_da_el_total()
    {
        foreach (var precio in new[] { 100m, 999m, 1234m, 4500m, 87650m })
        foreach (var cantidad in new[] { 1m, 3m, 0.25m, 1.375m })
        foreach (var iva in new[] { 0m, 5m, 19m })
        {
            var v = CalculadoraVenta.CalcularLinea(precio, cantidad, iva);
            Assert.Equal(v.Total, v.Base + v.Iva);
        }
    }

    [Fact]
    public void Desglose_agrupa_por_porcentaje_de_mayor_a_menor()
    {
        var lineas = new[]
        {
            (0m, CalculadoraVenta.CalcularLinea(2800m, 2m, 0m)),
            (19m, CalculadoraVenta.CalcularLinea(4500m, 1m, 19m)),
            (5m, CalculadoraVenta.CalcularLinea(12900m, 1m, 5m)),
            (19m, CalculadoraVenta.CalcularLinea(4500m, 1m, 19m)),
        };

        var desglose = CalculadoraVenta.DesglosarIva(lineas);

        Assert.Equal([19m, 5m, 0m], desglose.Select(d => d.Porcentaje));
        Assert.Equal(9000m, desglose[0].Total);
        Assert.Equal(1436.98m, desglose[0].Iva);
    }

    [Theory]
    [InlineData(25087, 30000, 4913)]
    [InlineData(25087, 25087, 0)]
    [InlineData(25087, 20000, -5087)]
    public void Cambio(decimal total, decimal recibido, decimal esperado) =>
        Assert.Equal(esperado, CalculadoraVenta.CalcularCambio(total, recibido));
}

public class RegistrarVentaDtoTests
{
    private static RegistrarVentaDto Venta(params LineaVentaDto[] lineas) =>
        new(Guid.NewGuid(), 1, lineas, [new PagoDto(MetodoPago.Efectivo, 10000m)], 2800m);

    [Fact]
    public void Venta_correcta_no_tiene_errores() =>
        Assert.Empty(Venta(new LineaVentaDto(1, 1m)).Validar());

    [Fact]
    public void Venta_sin_productos_no_es_valida() =>
        Assert.Contains(nameof(RegistrarVentaDto.Lineas), Venta().Validar().Keys);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.0001)]
    public void Cantidad_invalida_no_es_valida(decimal cantidad) =>
        Assert.Contains(nameof(RegistrarVentaDto.Lineas), Venta(new LineaVentaDto(1, cantidad)).Validar().Keys);

    [Fact]
    public void Sin_identificador_de_operacion_no_es_valida()
    {
        var venta = Venta(new LineaVentaDto(1, 1m)) with { IdOperacion = Guid.Empty };
        Assert.Contains(nameof(RegistrarVentaDto.IdOperacion), venta.Validar().Keys);
    }

    [Fact]
    public void Sin_pagos_no_es_valida()
    {
        var venta = Venta(new LineaVentaDto(1, 1m)) with { Pagos = [] };
        Assert.Contains(nameof(RegistrarVentaDto.Pagos), venta.Validar().Keys);
    }

    [Fact]
    public void Mixto_no_es_un_medio_de_pago_valido()
    {
        var venta = Venta(new LineaVentaDto(1, 1m)) with { Pagos = [new PagoDto(MetodoPago.Mixto, 2800m)] };
        Assert.Contains(nameof(RegistrarVentaDto.Pagos), venta.Validar().Keys);
    }

    [Fact]
    public void Medio_repetido_no_es_valido()
    {
        var venta = Venta(new LineaVentaDto(1, 1m)) with
        {
            Pagos = [new PagoDto(MetodoPago.Tarjeta, 1000m), new PagoDto(MetodoPago.Tarjeta, 1800m)],
        };
        Assert.Contains(nameof(RegistrarVentaDto.Pagos), venta.Validar().Keys);
    }

    [Fact]
    public void Pago_en_cero_no_es_valido()
    {
        var venta = Venta(new LineaVentaDto(1, 1m)) with { Pagos = [new PagoDto(MetodoPago.Nequi, 0m)] };
        Assert.Contains(nameof(RegistrarVentaDto.Pagos), venta.Validar().Keys);
    }
}

public class CalculadoraPagosTests
{
    [Fact]
    public void Efectivo_con_cambio()
    {
        var r = CalculadoraPagos.Calcular(25087m, [new PagoDto(MetodoPago.Efectivo, 30000m)]);
        Assert.True(r.EsValido);
        Assert.Equal(4913m, r.Cambio);
        Assert.Equal(30000m, r.Recibido);
        Assert.Equal(MetodoPago.Efectivo, r.Metodo);
        Assert.Equal(25087m, Assert.Single(r.Aplicados).Valor);
    }

    [Fact]
    public void Solo_tarjeta_exacto()
    {
        var r = CalculadoraPagos.Calcular(25087m, [new PagoDto(MetodoPago.Tarjeta, 25087m, "123456")]);
        Assert.True(r.EsValido);
        Assert.Equal(0m, r.Cambio);
        Assert.Equal(MetodoPago.Tarjeta, r.Metodo);
        Assert.Equal("123456", Assert.Single(r.Aplicados).Referencia);
    }

    [Fact]
    public void Tarjeta_no_puede_pasar_del_total()
    {
        var r = CalculadoraPagos.Calcular(25087m, [new PagoDto(MetodoPago.Tarjeta, 30000m)]);
        Assert.False(r.EsValido);
    }

    [Fact]
    public void Mixto_efectivo_y_nequi_con_cambio_del_efectivo()
    {
        // Total 50.000: paga 20.000 por Nequi y entrega un billete de 50.000 para el resto (30.000).
        var r = CalculadoraPagos.Calcular(50000m,
            [new PagoDto(MetodoPago.Efectivo, 50000m), new PagoDto(MetodoPago.Nequi, 20000m)]);
        Assert.True(r.EsValido);
        Assert.Equal(MetodoPago.Mixto, r.Metodo);
        Assert.Equal(20000m, r.Cambio);
        Assert.Equal(30000m, r.Aplicados.Single(p => p.MetodoPago == MetodoPago.Efectivo).Valor);
        Assert.Equal(20000m, r.Aplicados.Single(p => p.MetodoPago == MetodoPago.Nequi).Valor);
        Assert.Equal(50000m, r.Aplicados.Sum(p => p.Valor));
    }

    [Fact]
    public void Mixto_que_no_alcanza()
    {
        var r = CalculadoraPagos.Calcular(50000m,
            [new PagoDto(MetodoPago.Efectivo, 10000m), new PagoDto(MetodoPago.Daviplata, 20000m)]);
        Assert.False(r.EsValido);
        Assert.Equal(20000m, CalculadoraPagos.Falta(50000m,
            [new PagoDto(MetodoPago.Efectivo, 10000m), new PagoDto(MetodoPago.Daviplata, 20000m)]));
    }

    [Fact]
    public void Efectivo_que_se_devuelve_completo_no_queda_como_pago()
    {
        // Pagó todo con tarjeta y además entregó efectivo: se le devuelve todo el efectivo.
        var r = CalculadoraPagos.Calcular(10000m,
            [new PagoDto(MetodoPago.Efectivo, 5000m), new PagoDto(MetodoPago.Tarjeta, 10000m)]);
        Assert.True(r.EsValido);
        Assert.Equal(5000m, r.Cambio);
        Assert.Equal(MetodoPago.Tarjeta, r.Metodo);
        Assert.Single(r.Aplicados);
    }
}
