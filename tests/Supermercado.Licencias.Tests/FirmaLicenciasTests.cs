using System.Text;
using System.Text.Json;
using Supermercado.Contratos.Licencias;

namespace Supermercado.Licencias.Tests;

public class FirmaLicenciasTests
{
    private static readonly DateOnly Hoy = new(2026, 11, 30);

    private static DatosLicencia DatosDePrueba(DateOnly? vence = null) => new()
    {
        Cliente = "Supermercado de Prueba",
        Plan = "Estandar",
        Modulos = Planes.Predefinidos["Estandar"],
        MaxCajas = 3,
        EmitidaEl = Hoy,
        VenceEl = vence,
    };

    [Fact]
    public void Licencia_bien_firmada_es_valida_y_activa_sus_modulos()
    {
        var (privada, publica) = FirmaLicencias.CrearParDeClaves();
        var archivo = FirmaLicencias.Emitir(DatosDePrueba(), privada);

        var resultado = FirmaLicencias.Verificar(archivo, publica, Hoy);

        Assert.True(resultado.Valida, resultado.Mensaje);
        Assert.Equal("Estandar", resultado.Plan);
        Assert.Equal(3, resultado.MaxCajas);
        Assert.True(resultado.Permite(Modulo.Reportes));
        Assert.False(resultado.Permite(Modulo.FacturacionElectronica));
    }

    [Fact]
    public void Licencia_modificada_a_mano_se_rechaza()
    {
        var (privada, publica) = FirmaLicencias.CrearParDeClaves();
        var archivo = JsonSerializer.Deserialize<JsonElement>(FirmaLicencias.Emitir(DatosDePrueba(), privada));

        // Alguien intenta subirse a Premium editando el contenido.
        var contenido = Encoding.UTF8.GetString(Convert.FromBase64String(archivo.GetProperty("contenido").GetString()!));
        var trucado = Convert.ToBase64String(Encoding.UTF8.GetBytes(contenido.Replace("Estandar", "Premium")));
        var falso = $$"""{"version":1,"contenido":"{{trucado}}","firma":"{{archivo.GetProperty("firma").GetString()}}"}""";

        var resultado = FirmaLicencias.Verificar(falso, publica, Hoy);

        Assert.False(resultado.Valida);
        Assert.Equal(Planes.SinLicencia, resultado.ModulosActivos);
    }

    [Fact]
    public void Licencia_firmada_con_otra_clave_se_rechaza()
    {
        var (privadaAjena, _) = FirmaLicencias.CrearParDeClaves();
        var (_, publica) = FirmaLicencias.CrearParDeClaves();

        var resultado = FirmaLicencias.Verificar(FirmaLicencias.Emitir(DatosDePrueba(), privadaAjena), publica, Hoy);

        Assert.False(resultado.Valida);
    }

    [Fact]
    public void Licencia_vencida_vuelve_a_modulos_basicos()
    {
        var (privada, publica) = FirmaLicencias.CrearParDeClaves();
        var archivo = FirmaLicencias.Emitir(DatosDePrueba(vence: Hoy.AddDays(-1)), privada);

        var resultado = FirmaLicencias.Verificar(archivo, publica, Hoy);

        Assert.False(resultado.Valida);
        Assert.Contains("venció", resultado.Mensaje);
        Assert.Equal(1, resultado.MaxCajas);
        Assert.False(resultado.Permite(Modulo.Reportes));
    }

    [Fact]
    public void Licencia_sirve_hasta_el_dia_de_vencimiento_inclusive()
    {
        var (privada, publica) = FirmaLicencias.CrearParDeClaves();
        var archivo = FirmaLicencias.Emitir(DatosDePrueba(vence: Hoy), privada);

        Assert.True(FirmaLicencias.Verificar(archivo, publica, Hoy).Valida);
    }

    [Theory]
    [InlineData("")]
    [InlineData("esto no es json")]
    [InlineData("""{"version":1,"contenido":"@@@","firma":"@@@"}""")]
    public void Archivo_danado_no_rompe_el_programa(string texto)
    {
        var (_, publica) = FirmaLicencias.CrearParDeClaves();

        var resultado = FirmaLicencias.Verificar(texto, publica, Hoy);

        Assert.False(resultado.Valida);
        Assert.Equal(Planes.SinLicencia, resultado.ModulosActivos);
    }

    [Fact]
    public void Sin_clave_publica_configurada_funciona_en_modo_basico()
    {
        var (privada, _) = FirmaLicencias.CrearParDeClaves();

        var resultado = FirmaLicencias.Verificar(FirmaLicencias.Emitir(DatosDePrueba(), privada), "", Hoy);

        Assert.False(resultado.Valida);
        Assert.True(resultado.Permite(Modulo.Productos));
    }
}
