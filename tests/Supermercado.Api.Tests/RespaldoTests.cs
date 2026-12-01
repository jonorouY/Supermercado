using System.Net;
using System.Net.Http.Json;
using Supermercado.Api.Respaldos;
using Supermercado.Api.Tests.Integracion;
using Supermercado.Contratos;
using Supermercado.Contratos.Respaldos;

namespace Supermercado.Api.Tests;

/// <summary>Reglas de las copias de seguridad: nombres, cuáles se borran y cuándo toca la siguiente.</summary>
public class RespaldoReglasTests
{
    [Fact]
    public void El_nombre_lleva_la_fecha_y_se_puede_leer_de_vuelta()
    {
        var nombre = ServicioRespaldo.NombreArchivo(new DateTime(2026, 12, 1, 22, 5, 9));

        Assert.Equal("supermercado_20261201_220509.backup", nombre);
        Assert.Equal(new DateTime(2026, 12, 1, 22, 5, 9), ServicioRespaldo.FechaDelNombre(nombre)!.Value.DateTime);
        Assert.Null(ServicioRespaldo.FechaDelNombre("otra_cosa.backup"));
        Assert.Null(ServicioRespaldo.FechaDelNombre("supermercado_dañado.backup"));
    }

    [Fact]
    public void Se_conservan_las_mas_nuevas()
    {
        var nombres = Enumerable.Range(1, 5)
            .Select(d => ServicioRespaldo.NombreArchivo(new DateTime(2026, 12, d, 22, 0, 0)))
            .Append("supermercado_sin_fecha.backup") // un archivo que no es una copia nuestra no se toca
            .ToList();

        var borrar = ServicioRespaldo.CopiasParaBorrar(nombres, conservar: 3).ToList();

        Assert.Equal(["supermercado_20261202_220000.backup", "supermercado_20261201_220000.backup"], borrar);
    }

    [Fact]
    public void Siempre_queda_al_menos_una_copia()
    {
        var nombres = new[] { ServicioRespaldo.NombreArchivo(new DateTime(2026, 12, 1)), ServicioRespaldo.NombreArchivo(new DateTime(2026, 12, 2)) };
        Assert.Single(ServicioRespaldo.CopiasParaBorrar(nombres, conservar: 0));
    }

    [Theory]
    [InlineData(null, null, "22:00", 30, true)]
    [InlineData(@"D:\Copias", @"E:\USB", "7:30", 1, true)]
    [InlineData(@"Copias", null, "22:00", 30, false)]          // ruta incompleta
    [InlineData(@"D:\Copias", @"D:\Copias\", "22:00", 30, false)] // la extra igual a la principal
    [InlineData(null, null, "10 pm", 30, false)]                // hora mal escrita
    [InlineData(null, null, "22:00", 0, false)]                 // conservar al menos 1
    public void La_configuracion_se_valida(string? carpeta, string? extra, string hora, int conservar, bool valida)
    {
        Assert.Equal(valida, new ConfiguracionRespaldosDto(carpeta, extra, hora, conservar).Validar().Count == 0);
    }

    [Theory]
    [InlineData("2026-12-01 10:00", "2026-12-01 22:00")] // hoy más tarde
    [InlineData("2026-12-01 22:00", "2026-12-02 22:00")] // justo a la hora: la de mañana
    [InlineData("2026-12-01 23:30", "2026-12-02 22:00")] // ya pasó: mañana
    public void La_proxima_copia_es_hoy_o_manana(string ahora, string esperada)
    {
        Assert.Equal(DateTime.Parse(esperada), ServicioRespaldo.ProximaCopia(DateTime.Parse(ahora), new TimeOnly(22, 0)));
    }
}

/// <summary>Sacar una copia de verdad con pg_dump contra la base de datos de pruebas.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class RespaldoIntegracionTests(ServidorDePrueba servidor)
{
    [FactConPostgres]
    public async Task Hacer_copia_ahora_crea_el_archivo()
    {
        var estado = (await servidor.Admin.GetFromJsonAsync<EstadoRespaldosDto>(Rutas.Respaldos))!;
        Assert.Equal(servidor.CarpetaCopias, estado.Carpeta);
        Assert.False(estado.Automatico);

        var respuesta = await servidor.Admin.PostAsync(Rutas.Respaldos, null);
        respuesta.EnsureSuccessStatusCode();
        var resultado = (await respuesta.Content.ReadFromJsonAsync<ResultadoRespaldoDto>())!;

        if (estado.PgDump is null)
        {
            // Sin pg_dump no se puede copiar, pero el error debe decir qué falta.
            Assert.False(resultado.Exito);
            Assert.Contains("pg_dump", resultado.Mensaje);
            return;
        }

        Assert.True(resultado.Exito, resultado.Mensaje);
        Assert.True(resultado.TamanoBytes > 0);
        Assert.True(File.Exists(Path.Combine(servidor.CarpetaCopias, resultado.Archivo!)));

        var despues = (await servidor.Admin.GetFromJsonAsync<EstadoRespaldosDto>(Rutas.Respaldos))!;
        Assert.Contains(despues.Copias, c => c.Nombre == resultado.Archivo);
        Assert.Equal(resultado.Archivo, despues.Ultimo?.Archivo);
    }

    [FactConPostgres]
    public async Task Cambiar_la_configuracion_desde_la_caja()
    {
        var otra = Path.Combine(servidor.CarpetaCopias, "otra");
        var extra = Path.Combine(servidor.CarpetaCopias, "extra");
        try
        {
            var respuesta = await servidor.Admin.PutAsJsonAsync(Rutas.Respaldos + "/configuracion",
                new ConfiguracionRespaldosDto(otra, extra, "7:30", 10));
            Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
            var estado = (await respuesta.Content.ReadFromJsonAsync<EstadoRespaldosDto>())!;

            Assert.Equal(otra, estado.Carpeta);
            Assert.Equal(extra, estado.CarpetaExtra);
            Assert.Equal("07:30", estado.HoraDiaria);
            Assert.Equal(10, estado.Conservar);
            Assert.True(Directory.Exists(otra));

            var invalida = await servidor.Admin.PutAsJsonAsync(Rutas.Respaldos + "/configuracion",
                new ConfiguracionRespaldosDto("carpeta-relativa", null, "25:00", 0));
            Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        }
        finally
        {
            // Las demás pruebas esperan la carpeta original.
            (await servidor.Admin.PutAsJsonAsync(Rutas.Respaldos + "/configuracion",
                new ConfiguracionRespaldosDto(servidor.CarpetaCopias, null, "22:00", 30))).EnsureSuccessStatusCode();
        }
    }

    [FactConPostgres]
    public async Task Sin_ingresar_no_se_pueden_ver()
    {
        using var anonimo = servidor.CrearClienteSinSesion();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync(Rutas.Respaldos)).StatusCode);
    }
}
