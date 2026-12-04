using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public sealed class ValidacionVentaTests
{
    [Fact]
    public void Las_lineas_y_pagos_nulos_del_json_se_rechazan_con_errores_de_validacion()
    {
        var venta = new RegistrarVentaDto(Guid.NewGuid(), 1, [null!], [null!], 1000m);
        var errores = venta.Validar();
        Assert.Contains(nameof(RegistrarVentaDto.Lineas), errores.Keys);
        Assert.Contains(nameof(RegistrarVentaDto.Pagos), errores.Keys);

        var espera = new GuardarVentaEnEsperaDto(1, null, [null!]);
        Assert.Contains(nameof(GuardarVentaEnEsperaDto.Lineas), espera.Validar().Keys);
    }
}
