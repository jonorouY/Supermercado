using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Supermercado.Api.Datos;
using Supermercado.Api.Licenciamiento;
using Supermercado.Contratos;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Turnos;
using Supermercado.Licencias;

namespace Supermercado.Api.Tests.Integracion;

[Collection(ColeccionPostgres.Nombre)]
public sealed class LicenciamientoTests(ServidorDePrueba servidor)
{
    [FactConPostgres]
    public async Task Prueba_vence_y_detecta_retroceso_tras_reiniciar_y_local_reactiva()
    {
        var archivo = Path.Combine(servidor.CarpetaCopias, "prueba-reloj.lic");
        var estadoLocal = Path.Combine(servidor.CarpetaCopias, "DatosLicencia", "estado-prueba.json");
        var equipo = new IdentidadEquipo(new string('a', 64));
        var (claveAjena, _) = FirmaLicencias.CrearParDeClaves();
        var (privadaLocal, publicaLocal) = FirmaLicencias.CrearParDeClaves();
        var reloj = new RelojDePrueba();
        var inicio = DateTimeOffset.FromUnixTimeSeconds(reloj.Ahora.ToUnixTimeSeconds()).AddDays(-30).AddMinutes(2);
        reloj.Ahora = inicio;

        using (var host = servidor.CrearServidorConLicencia(archivo, publicaLocal, equipo, reloj))
        using (var api = CrearAdmin(host.CreateClient()))
        {
            Assert.False(File.Exists(estadoLocal));
            var estado = await LeerEstadoAsync(api);
            Assert.True(estado.Valida, estado.Mensaje);
            Assert.Equal(Planes.Prueba, estado.Plan);
            Assert.Equal(inicio.AddDays(30), estado.VencePruebaUtc);
            Assert.True(File.Exists(estadoLocal));
            Assert.False(File.Exists(archivo));
        }

        File.Delete(estadoLocal);
        reloj.Ahora = inicio.AddDays(10);
        using (var host = servidor.CrearServidorConLicencia(archivo, publicaLocal, equipo, reloj))
        using (var api = CrearAdmin(host.CreateClient()))
        {
            Assert.Equal(inicio.AddDays(30), (await LeerEstadoAsync(api)).VencePruebaUtc);
            Assert.True(File.Exists(estadoLocal));
            // Simula reemplazar PostgreSQL mientras se conserva la carpeta de datos.
            await using var ambito = host.Services.CreateAsyncScope();
            var db = ambito.ServiceProvider.GetRequiredService<PosDbContext>();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM reloj_licencia");
        }
        reloj.Ahora = reloj.Ahora.AddHours(-1);
        using var reinicio = servidor.CrearServidorConLicencia(archivo, publicaLocal, equipo, reloj);
        using var admin = CrearAdmin(reinicio.CreateClient());
        Assert.Contains("atrasado", (await LeerEstadoAsync(admin)).Mensaje);
        using var apertura = await admin.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(1, 0m));
        Assert.Equal(HttpStatusCode.Forbidden, apertura.StatusCode);
        using var ventas = await admin.GetAsync(Rutas.Ventas);
        ventas.EnsureSuccessStatusCode();
        using var cierre = await admin.PostAsJsonAsync($"{Rutas.Turnos}/{long.MaxValue}/cerrar", new { efectivoContado = 0 });
        Assert.Equal(HttpStatusCode.NotFound, cierre.StatusCode);

        reloj.Ahora = inicio.AddDays(30).AddSeconds(-1);
        Assert.True((await LeerEstadoAsync(admin)).Valida);
        reloj.Ahora = inicio.AddDays(30);
        Assert.Contains("terminó", (await LeerEstadoAsync(admin)).Mensaje);

        var local = new DatosLicencia
        {
            Cliente = "Pruebas",
            Plan = Planes.Local,
            Modulos = Planes.Predefinidos[Planes.Local],
            IdEquipo = new string('b', 64),
            EmitidaEl = DateOnly.FromDateTime(reloj.Ahora.UtcDateTime),
        };
        using var ajena = await ImportarAsync(admin, local, privadaLocal);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ajena.StatusCode);
        using var claveEquivocada = await ImportarAsync(admin, local with { IdEquipo = equipo.Id }, claveAjena);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, claveEquivocada.StatusCode);
        using var instalada = await ImportarAsync(admin, local with { IdEquipo = equipo.Id }, privadaLocal);
        instalada.EnsureSuccessStatusCode();
        var activada = await LeerEstadoAsync(admin);
        Assert.True(activada.Valida);
        Assert.Equal(Planes.Local, activada.Plan);
        Assert.Null(activada.VencePruebaUtc);
    }

    private HttpClient CrearAdmin(HttpClient api)
    {
        api.DefaultRequestHeaders.Authorization = servidor.Admin.DefaultRequestHeaders.Authorization;
        return api;
    }

    private static async Task<EstadoLicenciaDto> LeerEstadoAsync(HttpClient api) =>
        (await api.GetFromJsonAsync<EstadoLicenciaDto>(Rutas.Licencia))!;

    private static Task<HttpResponseMessage> ImportarAsync(HttpClient api, DatosLicencia datos, string clave) =>
        api.PostAsJsonAsync(Rutas.Licencia + "/local", new ArchivoLicenciaDto(FirmaLicencias.Emitir(datos, clave)));

    private sealed class RelojDePrueba : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Ahora;
    }
}
