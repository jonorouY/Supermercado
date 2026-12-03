namespace Supermercado.Api.Datos;

/// <summary>
/// Búsquedas por texto que no distinguen tildes ni mayúsculas: "cafe" encuentra "Café" y "nunez" a "Núñez".
/// En la base, la función <c>sin_tildes</c> (migración BuscarSinTildes) hace lo mismo que <see cref="Normalizar"/>:
/// las dos usan exactamente las mismas letras.
/// </summary>
public static class Busqueda
{
    // Misma lista que la función sin_tildes de la base. Si se cambia aquí, hay que cambiarla allá con una migración.
    internal const string ConTilde = "áàâäãéèêëíìîïóòôöõúùûüñçÁÀÂÄÃÉÈÊËÍÌÎÏÓÒÔÖÕÚÙÛÜÑÇ";
    internal const string SinTilde = "aaaaaeeeeiiiiooooouuuuncaaaaaeeeeiiiiooooouuuunc";

    /// <summary>En minúsculas y sin tildes, igual que <c>sin_tildes(...)</c> en la base.</summary>
    public static string Normalizar(string texto)
    {
        var letras = texto.ToCharArray();
        for (var i = 0; i < letras.Length; i++)
        {
            var posicion = ConTilde.IndexOf(letras[i]);
            if (posicion >= 0)
                letras[i] = SinTilde[posicion];
        }
        return new string(letras).ToLowerInvariant();
    }

    /// <summary>Patrón para LIKE: lo buscado, normalizado, en cualquier parte del texto.</summary>
    public static string Patron(string buscar) => $"%{Normalizar(buscar.Trim())}%";
}
