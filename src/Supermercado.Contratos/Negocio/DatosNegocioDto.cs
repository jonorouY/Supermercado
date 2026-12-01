namespace Supermercado.Contratos.Negocio;

/// <summary>
/// Datos del negocio que salen en el encabezado y el pie del tiquete. Son los mismos para todas
/// las cajas (se guardan en el servidor) y los edita el administrador con F10.
/// </summary>
/// <param name="Nombre">Nombre comercial, por ejemplo "Supermercado La Esquina".</param>
/// <param name="RazonSocial">Nombre legal si es distinto del comercial (opcional).</param>
/// <param name="Nit">NIT o cédula, por ejemplo "900.123.456-7".</param>
/// <param name="Encabezado">Líneas extra bajo los datos: régimen, resolución, horario... (opcional).</param>
/// <param name="MensajePie">Mensaje al final del tiquete, por ejemplo "¡Gracias por su compra!".</param>
public sealed record DatosNegocioDto(
    string Nombre,
    string? RazonSocial = null,
    string? Nit = null,
    string? Direccion = null,
    string? Ciudad = null,
    string? Telefono = null,
    string? Encabezado = null,
    string? MensajePie = null)
{
    public const int MaximoCorto = 100;
    public const int MaximoLargo = 500;

    /// <summary>Datos de un negocio que todavía no los ha llenado.</summary>
    public static DatosNegocioDto Vacio { get; } = new("");

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(Nombre))
            errores[nameof(Nombre)] = ["Escriba el nombre del negocio (sale arriba en el tiquete)."];

        Revisar(errores, nameof(Nombre), Nombre, MaximoCorto);
        Revisar(errores, nameof(RazonSocial), RazonSocial, MaximoCorto);
        Revisar(errores, nameof(Nit), Nit, 30);
        Revisar(errores, nameof(Direccion), Direccion, MaximoCorto);
        Revisar(errores, nameof(Ciudad), Ciudad, MaximoCorto);
        Revisar(errores, nameof(Telefono), Telefono, 50);
        Revisar(errores, nameof(Encabezado), Encabezado, MaximoLargo);
        Revisar(errores, nameof(MensajePie), MensajePie, MaximoLargo);

        return errores;
    }

    /// <summary>Los mismos datos sin espacios sobrantes, y null en lo que quedó vacío.</summary>
    public DatosNegocioDto Limpio() => new(
        (Nombre ?? "").Trim(),
        Recortar(RazonSocial),
        Recortar(Nit),
        Recortar(Direccion),
        Recortar(Ciudad),
        Recortar(Telefono),
        RecortarLineas(Encabezado),
        RecortarLineas(MensajePie));

    private static void Revisar(Dictionary<string, string[]> errores, string campo, string? valor, int maximo)
    {
        if (valor is not null && valor.Trim().Length > maximo)
            errores.TryAdd(campo, [$"Máximo {maximo} caracteres."]);
    }

    private static string? Recortar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    /// <summary>Quita espacios de cada línea y las líneas vacías del principio y del final.</summary>
    private static string? RecortarLineas(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var lineas = texto.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim());
        return string.Join("\n", lineas).Trim('\n');
    }
}
