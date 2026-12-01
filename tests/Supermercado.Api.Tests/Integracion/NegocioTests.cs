using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Negocio;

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

        var leidos = await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio);
        Assert.Equal(new DatosNegocioDto("Supermercado La Esquina", Nit: "900.123.456-7",
            MensajePie: "¡Gracias por su compra!"), leidos);

        // Guardar otra vez reemplaza (sigue habiendo una sola fila).
        (await Api.PutAsJsonAsync(Rutas.Negocio, new DatosNegocioDto("Tienda Don José"))).EnsureSuccessStatusCode();
        Assert.Equal(new DatosNegocioDto("Tienda Don José"), await Api.GetFromJsonAsync<DatosNegocioDto>(Rutas.Negocio));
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
