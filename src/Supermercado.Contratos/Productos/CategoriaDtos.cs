namespace Supermercado.Contratos.Productos;

/// <summary>Una categoría de productos (Lácteos, Aseo, Bebidas...) con cuántos productos activos tiene.</summary>
public sealed record CategoriaDto(int Id, string Nombre, int CantidadProductos = 0);

/// <summary>Crear o renombrar una categoría.</summary>
public sealed record GuardarCategoriaDto(string Nombre)
{
    public const int MaximoNombre = 50;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (RevisarNombre(Nombre) is { } error)
            errores[nameof(Nombre)] = [error];
        return errores;
    }

    /// <summary>Error para mostrar si el nombre no sirve (null si está bien). Vacío no se acepta.</summary>
    public static string? RevisarNombre(string? nombre)
    {
        var limpio = Limpiar(nombre);
        if (limpio.Length == 0)
            return "Escriba el nombre de la categoría.";
        if (limpio.Length > MaximoNombre)
            return $"El nombre de la categoría puede tener máximo {MaximoNombre} letras.";
        return null;
    }

    /// <summary>Sin espacios al principio ni al final, ni dobles en medio: "  Aseo   hogar " → "Aseo hogar".</summary>
    public static string Limpiar(string? nombre) =>
        string.Join(' ', (nombre ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
