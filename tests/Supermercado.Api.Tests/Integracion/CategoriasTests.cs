using System.Net;
using System.Net.Http.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;

namespace Supermercado.Api.Tests.Integracion;

/// <summary>
/// Categorías: se crean solas al guardar un producto, no se repiten (sin importar mayúsculas), filtran la lista
/// de productos y al eliminarlas los productos quedan sin categoría.
/// </summary>
[Collection(ColeccionPostgres.Nombre)]
public sealed class CategoriasTests(ServidorDePrueba servidor)
{
    private HttpClient Api => servidor.Admin;

    [FactConPostgres]
    public async Task Al_guardar_un_producto_la_categoria_se_crea_o_se_reutiliza()
    {
        var nombre = "Lácteos " + Sufijo();
        var leche = await CrearProductoAsync("Leche", "  " + nombre + "  ");
        Assert.Equal(nombre, leche.Categoria);
        Assert.NotNull(leche.CategoriaId);

        // Otra forma de escribirla (minúsculas) usa la misma categoría.
        var queso = await CrearProductoAsync("Queso", nombre.ToLowerInvariant());
        Assert.Equal(leche.CategoriaId, queso.CategoriaId);
        Assert.Equal(nombre, queso.Categoria);

        var categorias = (await Api.GetFromJsonAsync<List<CategoriaDto>>(Rutas.Categorias))!;
        var categoria = Assert.Single(categorias, c => c.Nombre == nombre);
        Assert.Equal(2, categoria.CantidadProductos);
    }

    [FactConPostgres]
    public async Task Modificar_sin_categoria_la_conserva_y_vacio_la_quita()
    {
        var producto = await CrearProductoAsync("Jabón", "Aseo " + Sufijo());

        var sinTocar = await ActualizarAsync(producto, categoria: null);
        Assert.Equal(producto.CategoriaId, sinTocar.CategoriaId);

        var quitada = await ActualizarAsync(sinTocar, categoria: "");
        Assert.Null(quitada.CategoriaId);
        Assert.Null(quitada.Categoria);
    }

    [FactConPostgres]
    public async Task Filtra_los_productos_por_categoria_y_sin_categoria()
    {
        var bebidas = "Bebidas " + Sufijo();
        var gaseosa = await CrearProductoAsync("Gaseosa", bebidas);
        var sinCategoria = await CrearProductoAsync("Suelto", null);

        var deBebidas = (await Api.GetFromJsonAsync<List<ProductoDto>>($"{Rutas.Productos}?categoriaId={gaseosa.CategoriaId}"))!;
        Assert.Equal([gaseosa.Id], deBebidas.Select(p => p.Id));

        var sinCat = (await Api.GetFromJsonAsync<List<ProductoDto>>(
            $"{Rutas.Productos}?categoriaId=0&buscar={sinCategoria.CodigoBarras}"))!;
        Assert.Equal([sinCategoria.Id], sinCat.Select(p => p.Id));
    }

    [FactConPostgres]
    public async Task Crear_renombrar_y_no_repetir()
    {
        var nombre = "Panadería " + Sufijo();
        var creada = await (await Api.PostAsJsonAsync(Rutas.Categorias, new GuardarCategoriaDto(nombre)))
            .Content.ReadFromJsonAsync<CategoriaDto>();

        var repetida = await Api.PostAsJsonAsync(Rutas.Categorias, new GuardarCategoriaDto(nombre.ToUpperInvariant()));
        Assert.Equal(HttpStatusCode.BadRequest, repetida.StatusCode);

        var vacia = await Api.PostAsJsonAsync(Rutas.Categorias, new GuardarCategoriaDto("   "));
        Assert.Equal(HttpStatusCode.BadRequest, vacia.StatusCode);

        var renombrada = await Api.PutAsJsonAsync($"{Rutas.Categorias}/{creada!.Id}", new GuardarCategoriaDto(nombre + " y repostería"));
        Assert.Equal(nombre + " y repostería", (await renombrada.Content.ReadFromJsonAsync<CategoriaDto>())!.Nombre);
    }

    [FactConPostgres]
    public async Task Al_eliminar_la_categoria_los_productos_quedan_sin_categoria()
    {
        var producto = await CrearProductoAsync("Galletas", "Mecato " + Sufijo());

        var respuesta = await Api.DeleteAsync($"{Rutas.Categorias}/{producto.CategoriaId}");
        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);

        var despues = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}");
        Assert.Null(despues!.CategoriaId);
        Assert.Equal(HttpStatusCode.NotFound, (await Api.DeleteAsync($"{Rutas.Categorias}/{producto.CategoriaId}")).StatusCode);
    }

    [FactConPostgres]
    public async Task Al_eliminar_la_categoria_sus_productos_pueden_pasar_a_otra()
    {
        var producto = await CrearProductoAsync("Arequipe", "Dulces " + Sufijo());
        var otro = await CrearProductoAsync("Bocadillo", "Postres " + Sufijo());

        var mismo = await Api.DeleteAsync($"{Rutas.Categorias}/{producto.CategoriaId}?pasarA={producto.CategoriaId}");
        Assert.Equal(HttpStatusCode.BadRequest, mismo.StatusCode);
        var noExiste = await Api.DeleteAsync($"{Rutas.Categorias}/{producto.CategoriaId}?pasarA=999999999");
        Assert.Equal(HttpStatusCode.BadRequest, noExiste.StatusCode);

        var respuesta = await Api.DeleteAsync($"{Rutas.Categorias}/{producto.CategoriaId}?pasarA={otro.CategoriaId}");
        Assert.Equal(HttpStatusCode.NoContent, respuesta.StatusCode);

        var despues = await Api.GetFromJsonAsync<ProductoDto>($"{Rutas.Productos}/{producto.Id}");
        Assert.Equal(otro.CategoriaId, despues!.CategoriaId);
    }

    [FactConPostgres]
    public async Task Sin_sesion_no_se_pueden_crear()
    {
        var respuesta = await servidor.CrearClienteSinSesion().PostAsJsonAsync(Rutas.Categorias, new GuardarCategoriaDto("X"));
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    // ───────────────────────────── Ayudantes ─────────────────────────────

    private static string Sufijo() => Guid.NewGuid().ToString("N")[..6];

    private async Task<ProductoDto> CrearProductoAsync(string nombre, string? categoria)
    {
        var codigo = "C" + Guid.NewGuid().ToString("N")[..12];
        var respuesta = await Api.PostAsJsonAsync(Rutas.Productos,
            new GuardarProductoDto(codigo, nombre + " " + codigo, 2_000m, 1_000m, 0m, 5m, Categoria: categoria));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }

    private async Task<ProductoDto> ActualizarAsync(ProductoDto p, string? categoria)
    {
        var respuesta = await Api.PutAsJsonAsync($"{Rutas.Productos}/{p.Id}",
            new GuardarProductoDto(p.CodigoBarras, p.Nombre, p.PrecioVenta, p.Costo, p.PorcentajeIva, p.Stock,
                Version: p.Version, Categoria: categoria));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>())!;
    }
}
