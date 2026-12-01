using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>Los datos del negocio (encabezado del tiquete) se guardan en el servidor y los ven todas las cajas.</summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class NegocioTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Guardar_y_leer_los_datos_del_negocio()
    {
        var datos = new DatosNegocioDto("  Supermercado La Esquina ", Nit: "900.123.456-7", Telefono: " ",
            MensajePie: "¡Gracias por su compra!\n");

        var respuesta = await Api.PutAsJsonAsync(Rutas.Negocio, datos);
        respuesta.EnsureSuccessStatusCode();

        // El servidor siempre devuelve el formato de la balanza (el común si nunca se configuró).
        var leidos = await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio);
        Assert.Equal(new DatosNegocioDto("Supermercado La Esquina", Nit: "900.123.456-7",
            MensajePie: "¡Gracias por su compra!", Balanza: FormatoBalanza.PorDefecto), leidos);

        // Guardar otra vez reemplaza (sigue habiendo una sola fila).
        (await Api.PutAsJsonAsync(Rutas.Negocio, new DatosNegocioDto("Tienda Don José"))).EnsureSuccessStatusCode();
        Assert.Equal(new DatosNegocioDto("Tienda Don José", Balanza: FormatoBalanza.PorDefecto),
            await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio));
    }

    [FactConPostgres]
    public async Task El_formato_de_la_balanza_se_guarda_y_se_valida()
    {
        var original = (await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio))!;
        var nombre = string.IsNullOrWhiteSpace(original.Nombre) ? "Tienda" : original.Nombre;
        try
        {
            var otro = new FormatoBalanza("29", 4, 6, 3);
            (await Api.PutAsJsonAsync(Rutas.Negocio, original with { Nombre = nombre, Balanza = otro })).EnsureSuccessStatusCode();
            Assert.Equal(otro, (await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio))!.Balanza);

            // No cabe en 13 dígitos: 3 + 6 + 6 + control = 16.
            var malo = await Api.PutAsJsonAsync(Rutas.Negocio, original with { Nombre = nombre, Balanza = new FormatoBalanza("299", 6, 6, 3) });
            Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
        }
        finally
        {
            (await Api.PutAsJsonAsync(Rutas.Negocio, original with { Nombre = nombre, Balanza = FormatoBalanza.PorDefecto }))
                .EnsureSuccessStatusCode();
        }
    }

    [FactConPostgres]
    public async Task Sin_nombre_no_se_guarda()
    {
        var respuesta = await Api.PutAsJsonAsync(Rutas.Negocio, new DatosNegocioDto("   "));
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [FactConPostgres]
    public async Task Sin_ingresar_no_se_pueden_ver()
    {
        using var anonimo = servidor.CrearClienteSinSesion();
        var respuesta = await anonimo.GetAsync(Rutas.Negocio);
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }
}
