using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Supermercado.Contratos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Eliminar usuarios: solo los que nunca trabajaron. Uno con turnos o ventas se desactiva (no se pierde el historial).
/// Nadie se elimina a sí mismo.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class EliminarUsuariosTests(ServidorDePrueba servidor)
{
    private HttpClient Admin => servidor.Admin;

    [FactConPostgres]
    public async Task Un_usuario_sin_historial_se_elimina()
    {
        var (usuario, _) = await CrearCajeroAsync();

        var respuesta = await Admin.DeleteAsync($"{Rutas.Usuarios}/{usuario.Id}");
        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);

        var lista = (await Admin.GetFromJsonAsync<List<UsuarioDto>>(Rutas.Usuarios))!;
        Assert.DoesNotContain(lista, u => u.Id == usuario.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await Admin.DeleteAsync($"{Rutas.Usuarios}/{usuario.Id}")).StatusCode);
    }

    [FactConPostgres]
    public async Task Un_usuario_con_turnos_no_se_elimina()
    {
        var (usuario, nombreUsuario) = await CrearCajeroAsync();

        // Ingresa y abre un turno: ya tiene historial.
        var cajero = servidor.CrearClienteSinSesion();
        var ingreso = await cajero.PostAsJsonAsync(Rutas.Sesion, new IniciarSesionDto(nombreUsuario, "clave-cajero", 95));
        Assert.True(ingreso.IsSuccessStatusCode, await ingreso.Content.ReadAsStringAsync());
        var sesion = (await ingreso.Content.ReadFromJsonAsync<SesionDto>())!;
        cajero.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        (await cajero.PostAsJsonAsync(Rutas.Turnos, new AbrirTurnoDto(95, 0m))).EnsureSuccessStatusCode();

        var respuesta = await Admin.DeleteAsync($"{Rutas.Usuarios}/{usuario.Id}");
        Assert.True(respuesta.StatusCode == HttpStatusCode.Conflict, await respuesta.Content.ReadAsStringAsync());
        var problema = (await respuesta.Content.ReadFromJsonAsync<ProblemDetails>())!;
        Assert.Equal(Problemas.UsuarioConHistorial, problema.Title);

        var lista = (await Admin.GetFromJsonAsync<List<UsuarioDto>>(Rutas.Usuarios))!;
        Assert.Contains(lista, u => u.Id == usuario.Id);
    }

    [FactConPostgres]
    public async Task Nadie_se_elimina_a_si_mismo()
    {
        var lista = (await Admin.GetFromJsonAsync<List<UsuarioDto>>(Rutas.Usuarios))!;
        var yo = lista.First(u => u.Nombre == "Administrador de pruebas");

        var respuesta = await Admin.DeleteAsync($"{Rutas.Usuarios}/{yo.Id}");
        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
    }

    private async Task<(UsuarioDto Usuario, string NombreUsuario)> CrearCajeroAsync()
    {
        var nombreUsuario = "borrar" + Guid.NewGuid().ToString("N")[..8];
        var respuesta = await Admin.PostAsJsonAsync(Rutas.Usuarios,
            new GuardarUsuarioDto("Cajero para borrar", nombreUsuario, Rol.Cajero, true, "clave-cajero", DebeCambiarClave: false));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return ((await respuesta.Content.ReadFromJsonAsync<UsuarioDto>())!, nombreUsuario);
    }
}
