namespace Supermercado.Api.Licenciamiento;

/// <summary>
/// Clave pública con la que el servidor comprueba que una licencia es auténtica.
///
/// Mientras esté vacía, el programa funciona en modo "Sin licencia" (solo módulos básicos).
/// Para generar sus claves vea el README, sección "Licencias".
/// </summary>
public static class ClavePublica
{
    public const string Valor = "";
}
