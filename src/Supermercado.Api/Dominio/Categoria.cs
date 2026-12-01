namespace Supermercado.Api.Dominio;

/// <summary>
/// Categoría de productos (tabla "categorias"): Lácteos, Aseo, Bebidas... Es opcional en cada producto.
/// Si se elimina, sus productos quedan sin categoría.
/// </summary>
public class Categoria
{
    public int Id { get; set; }

    /// <summary>Sin espacios sobrantes. No se repite (sin importar mayúsculas).</summary>
    public string Nombre { get; set; } = "";
}
