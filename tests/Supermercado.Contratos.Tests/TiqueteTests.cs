using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Contratos.Tests;

public class TiqueteTests
{
    private static readonly DatosNegocioDto Negocio = new(
        "Supermercado La Esquina del Barrio San José",
        RazonSocial: "Inversiones La Esquina S.A.S.",
        Nit: "900.123.456-7",
        Direccion: "Calle 10 # 20-30 Local 2",
        Ciudad: "Medellín",
        Telefono: "604 123 4567",
        Encabezado: "Responsable de IVA\nHorario: 7 a. m. a 9 p. m.",
        MensajePie: "¡Gracias por su compra! Vuelva pronto, lo esperamos con los mejores precios del barrio.");

    private static VentaDto Venta() => new(
        Id: 12345,
        FechaHora: new DateTimeOffset(2026, 12, 1, 15, 30, 0, TimeSpan.FromHours(-5)),
        NumeroCaja: 2,
        Subtotal: 1_092_437m,
        TotalIva: 107_563m,
        Total: 1_200_000m,
        MetodoPago: MetodoPago.Mixto,
        Recibido: 1_250_000m,
        Cambio: 50_000m,
        Pagos:
        [
            new PagoDto(MetodoPago.Efectivo, 250_000m),
            new PagoDto(MetodoPago.Tarjeta, 1_000_000m, "AUT-998877665544"),
        ],
        Lineas:
        [
            new DetalleVentaDto(1, "7702001000011", "Arroz Diana 500 g", 1m, 2_800m, 0m, 2_800m, 0m, 2_800m),
            new DetalleVentaDto(2, "7702001000028",
                "Aceite de girasol extra premium Gourmet botella familiar de 3000 ml", 3m, 25_900m, 19m, 65_294m, 12_406m, 77_700m),
            new DetalleVentaDto(3, "2000001", "Queso campesino", 0.755m, 22_000m, 5m, 15_819m, 791m, 16_610m),
            new DetalleVentaDto(4, "7702001000035", "Televisor LED 55 pulgadas marca muy larga sin espacios" +
                "SUPERCALIFRAGILISTICOESPIALIDOSO", 1m, 1_102_890m, 19m, 926_798m, 176_092m, 1_102_890m),
        ],
        DesgloseIva:
        [
            new ResumenIvaDto(0m, 2_800m, 0m, 2_800m),
            new ResumenIvaDto(5m, 15_819m, 791m, 16_610m),
            new ResumenIvaDto(19m, 992_092m, 188_498m, 1_180_590m),
        ]);

    private static TurnoDto Turno() => new(
        Id: 77, NumeroCaja: 2, UsuarioId: 5, Cajero: "Ana María Rodríguez",
        AbiertoEl: new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.FromHours(-5)), BaseInicial: 200_000m,
        CerradoEl: new DateTimeOffset(2026, 12, 1, 21, 0, 0, TimeSpan.FromHours(-5)), CerradoPor: "Administrador",
        CantidadVentas: 154, TotalVentas: 3_450_000m, TotalIva: 412_000m,
        PorMetodoPago:
        [
            new TotalPorMetodoPagoDto(MetodoPago.Efectivo, 120, 2_000_000m),
            new TotalPorMetodoPagoDto(MetodoPago.Daviplata, 34, 1_450_000m),
        ],
        EfectivoEsperado: 2_200_000m, EfectivoContado: 2_195_000m, Diferencia: -5_000m,
        Observaciones: "Faltaron cinco mil pesos, se revisará con la cámara.\nTodo lo demás en orden.");

    public static TheoryData<int> Anchos => [DisenoTiquete.ColumnasPapel58, 42, DisenoTiquete.ColumnasPapel80];

    [Theory]
    [MemberData(nameof(Anchos))]
    public void Ninguna_linea_de_la_venta_se_sale_del_papel(int columnas) =>
        RevisarAncho(DisenoTiquete.Venta(Negocio, Venta(), "Ana María Rodríguez", columnas), columnas);

    [Theory]
    [MemberData(nameof(Anchos))]
    public void Ninguna_linea_del_cierre_se_sale_del_papel(int columnas) =>
        RevisarAncho(DisenoTiquete.Cierre(Negocio, Turno(), columnas), columnas);

    [Theory]
    [MemberData(nameof(Anchos))]
    public void Ninguna_linea_de_la_prueba_se_sale_del_papel(int columnas) =>
        RevisarAncho(DisenoTiquete.Prueba(Negocio, "EPSON TM-T20II Receipt5 (impresora de la caja principal)", columnas), columnas);

    [Fact]
    public void El_tiquete_de_venta_trae_los_datos_importantes()
    {
        var texto = string.Join("\n", DisenoTiquete.Venta(Negocio, Venta(), "Ana", 48).Select(l => l.Texto));

        Assert.Contains("NIT 900.123.456-7", texto);
        Assert.Contains("Venta #12345", texto);
        Assert.Contains("Caja 2", texto);
        Assert.Contains("Cajero: Ana", texto);
        Assert.Contains("$1.200.000", texto);
        Assert.Contains("Cambio", texto);
        Assert.Contains("$50.000", texto);
        Assert.Contains("Aprob.: AUT-998877665544", texto);
        Assert.Contains("3 x $25.900", texto);
        Assert.Contains("0,755 x $22.000", texto);
        Assert.Contains("¡Gracias por su compra!", texto);
    }

    [Fact]
    public void El_total_sale_grande_y_en_negrita()
    {
        var total = DisenoTiquete.Venta(Negocio, Venta(), null, 48).Single(l => l.Texto.StartsWith("TOTAL"));
        Assert.True(total.Grande);
        Assert.True(total.Negrita);
    }

    [Fact]
    public void Sin_datos_del_negocio_el_tiquete_sale_sin_encabezado()
    {
        var lineas = DisenoTiquete.Venta(DatosNegocioDto.Vacio, Venta(), null, 32);
        Assert.StartsWith("---", lineas[0].Texto);
    }

    [Theory]
    [MemberData(nameof(Anchos))]
    public void La_venta_anulada_sale_marcada_y_sin_salirse_del_papel(int columnas)
    {
        var anulada = Venta() with { AnuladaEl = DateTimeOffset.Now, MotivoAnulacion = "El cliente no llevó los productos" };
        var lineas = DisenoTiquete.Venta(Negocio, anulada, "Ana", columnas);

        RevisarAncho(lineas, columnas);
        Assert.Equal(2, lineas.Count(l => l.Texto.Contains("ANULADA") && l.Grande)); // arriba y abajo
        Assert.Contains(lineas, l => l.Texto.Contains("Motivo: El cliente"));
    }

    [Fact]
    public void El_cierre_muestra_las_anuladas()
    {
        var texto = string.Join("\n", DisenoTiquete.Cierre(Negocio, Turno() with { CantidadAnuladas = 2, TotalAnulado = 8_000m }, 48)
            .Select(l => l.Texto));
        Assert.Contains("Anuladas (2, no suman)", texto);
        Assert.Contains("$8.000", texto);
    }

    [Theory]
    [MemberData(nameof(Anchos))]
    public void El_comprobante_de_caja_no_se_sale_del_papel(int columnas)
    {
        var movimiento = new MovimientoCajaDto(15, 77, TipoMovimientoCaja.Gasto, 135_000m,
            "Pago a Distribuidora de Lácteos del Oriente Antioqueño factura FE-998877", "Administrador General", DateTimeOffset.Now);
        var lineas = DisenoTiquete.MovimientoCaja(Negocio, movimiento, 2, "Ana María Rodríguez", columnas);

        RevisarAncho(lineas, columnas);
        var texto = string.Join("\n", lineas.Select(l => l.Texto));
        Assert.Contains("GASTO DE CAJA", texto);
        Assert.Contains("$135.000", texto);
        Assert.Contains("Firma de quien recibe", texto);
    }

    [Fact]
    public void El_cierre_muestra_retiros_gastos_e_ingresos()
    {
        var texto = string.Join("\n", DisenoTiquete.Cierre(Negocio,
            Turno() with { TotalIngresos = 50_000m, TotalRetiros = 1_000_000m, TotalGastos = 35_000m }, 48).Select(l => l.Texto));
        Assert.Contains("+ Ingresos a la caja", texto);
        Assert.Contains("- Retiros", texto);
        Assert.Contains("$1.000.000", texto);
        Assert.Contains("- Gastos", texto);
    }

    [Fact]
    public void El_efectivo_esperado_incluye_los_movimientos_de_caja()
    {
        Assert.Equal(200_000m + 500_000m + 50_000m - 300_000m - 35_000m,
            CalculadoraCierre.EfectivoEsperado(200_000m, 500_000m, ingresos: 50_000m, retiros: 300_000m, gastos: 35_000m));
        Assert.Equal(700_000m, CalculadoraCierre.EfectivoEsperado(200_000m, 500_000m));
    }

    [Theory]
    [InlineData(TipoMovimientoCaja.Retiro, 50_000, "Caja fuerte", true)]
    [InlineData(TipoMovimientoCaja.Gasto, 0, "Pago", false)]
    [InlineData(TipoMovimientoCaja.Gasto, -100, "Pago", false)]
    [InlineData(TipoMovimientoCaja.Ingreso, 10_000, "  ", false)]
    [InlineData((TipoMovimientoCaja)99, 10_000, "Pago", false)]
    public void Movimiento_de_caja_valida_los_datos(TipoMovimientoCaja tipo, decimal valor, string concepto, bool valido)
    {
        Assert.Equal(valido, new RegistrarMovimientoCajaDto(tipo, valor, concepto).Validar().Count == 0);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("  a ", false)]
    [InlineData("Error al cobrar", true)]
    public void Anular_exige_motivo(string motivo, bool valido)
    {
        Assert.Equal(valido, new AnularVentaDto(motivo).Validar().Count == 0);
    }

    [Fact]
    public void El_cierre_dice_si_falta_dinero()
    {
        var texto = string.Join("\n", DisenoTiquete.Cierre(Negocio, Turno(), 48).Select(l => l.Texto));
        Assert.Contains("FALTA $5.000", texto);
        Assert.Contains("Daviplata (34)", texto);
        Assert.Contains("Cerrado por: Administrador", texto);
    }

    [Theory]
    [InlineData("Total", "$5.000", 20, "Total         $5.000")]
    [InlineData("Un nombre muy largo que no cabe", "$5.000", 20, "Un nombre muy $5.000")]
    public void DosColumnas_llena_el_ancho(string izquierda, string derecha, int ancho, string esperado)
    {
        Assert.Equal(esperado, DisenoTiquete.DosColumnas(izquierda, derecha, ancho));
    }

    [Fact]
    public void Envolver_no_corta_palabras()
    {
        Assert.Equal(["Arroz Diana", "500 g"], DisenoTiquete.Envolver("Arroz Diana 500 g", 12));
        Assert.Equal(["ABCDE", "FGHIJ", "K"], DisenoTiquete.Envolver("ABCDEFGHIJK", 5));
        Assert.Equal([""], DisenoTiquete.Envolver("", 10));
    }

    [Fact]
    public void SinTildes_cambia_las_letras_con_tilde()
    {
        Assert.Equal("Aceite Nino Jose Gracias!", DisenoTiquete.SinTildes("Aceite Niño José ¡Gracias!"));
    }

    [Theory]
    [InlineData(1_200_000, "$1.200.000")]
    [InlineData(0, "$0")]
    [InlineData(2800.5, "$2.800,50")]
    [InlineData(-5000, "-$5.000")]
    public void Dinero_con_formato_colombiano(decimal valor, string esperado)
    {
        Assert.Equal(esperado, DisenoTiquete.Dinero(valor));
    }

    [Fact]
    public void Datos_del_negocio_exigen_el_nombre()
    {
        Assert.Contains(nameof(DatosNegocioDto.Nombre), DatosNegocioDto.Vacio.Validar().Keys);
        Assert.Empty(Negocio.Validar());
    }

    [Fact]
    public void Datos_del_negocio_se_limpian()
    {
        var limpio = new DatosNegocioDto("  Tienda  ", Nit: "   ", Encabezado: "\n  Línea 1  \r\n Línea 2 \n\n").Limpio();
        Assert.Equal("Tienda", limpio.Nombre);
        Assert.Null(limpio.Nit);
        Assert.Equal("Línea 1\nLínea 2", limpio.Encabezado);
    }

    [Fact]
    public void Si_el_negocio_no_cobra_iva_el_tiquete_no_lo_muestra()
    {
        var sinIva = Negocio with { CobraIva = false, Encabezado = "Horario: 7 a. m. a 9 p. m." };
        var venta = Venta() with
        {
            Subtotal = 1_200_000m,
            TotalIva = 0m,
            DesgloseIva = [new ResumenIvaDto(0m, 1_200_000m, 0m, 1_200_000m)],
        };

        var texto = string.Join("\n", DisenoTiquete.Venta(sinIva, venta, "Ana", 42).Select(l => l.Texto));
        var cierre = string.Join("\n", DisenoTiquete.Cierre(sinIva, Turno() with { TotalIva = 0m }, 42).Select(l => l.Texto));

        Assert.DoesNotContain("IVA", texto);
        Assert.DoesNotContain("Tarifa", texto);
        Assert.Contains("TOTAL", texto);
        Assert.DoesNotContain("IVA incluido", cierre);

        // Una venta vieja que sí tenía IVA lo sigue mostrando al reimprimirla.
        Assert.Contains("IVA", string.Join("\n", DisenoTiquete.Venta(sinIva, Venta(), "Ana", 42).Select(l => l.Texto)));
        // Y la opción viene marcada por defecto y se conserva al limpiar.
        Assert.True(new DatosNegocioDto("Tienda").CobraIva);
        Assert.False(sinIva.Limpio().CobraIva);
    }

    private static void RevisarAncho(IReadOnlyList<LineaTiquete> lineas, int columnas)
    {
        Assert.NotEmpty(lineas);
        foreach (var linea in lineas)
        {
            var maximo = linea.Grande ? columnas / 2 : columnas;
            Assert.True(linea.Texto.Length <= maximo,
                $"La línea «{linea.Texto}» tiene {linea.Texto.Length} letras y el máximo es {maximo}.");
        }
    }
}
