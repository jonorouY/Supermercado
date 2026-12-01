namespace Supermercado.Contratos.Proveedores;

/// <summary>Un proveedor: datos de contacto para hacer los pedidos.</summary>
/// <param name="Contacto">El vendedor o persona con quien se habla.</param>
/// <param name="DiasVisita">Cuándo pasa el vendedor o se hace el pedido, por ejemplo "Lunes y jueves".</param>
public sealed record ProveedorDto(
    int Id,
    string Nombre,
    string? Nit = null,
    string? Telefono = null,
    string? Contacto = null,
    string? DiasVisita = null,
    string? Notas = null);

/// <summary>Datos para crear o modificar un proveedor.</summary>
public sealed record GuardarProveedorDto(
    string Nombre,
    string? Nit = null,
    string? Telefono = null,
    string? Contacto = null,
    string? DiasVisita = null,
    string? Notas = null)
{
    public const int MaximoNombre = 150;
    public const int MaximoNotas = 500;

    public Dictionary<string, string[]> Validar()
    {
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(Nombre))
            errores[nameof(Nombre)] = ["Escriba el nombre del proveedor."];
        else if (Nombre.Trim().Length > MaximoNombre)
            errores[nameof(Nombre)] = [$"El nombre puede tener máximo {MaximoNombre} caracteres."];

        Revisar(errores, nameof(Nit), Nit, 30);
        Revisar(errores, nameof(Telefono), Telefono, 60);
        Revisar(errores, nameof(Contacto), Contacto, 100);
        Revisar(errores, nameof(DiasVisita), DiasVisita, 100);
        Revisar(errores, nameof(Notas), Notas, MaximoNotas);
        return errores;
    }

    /// <summary>Los mismos datos sin espacios sobrantes y con null en lo que quedó vacío.</summary>
    public GuardarProveedorDto Limpio() => new(
        (Nombre ?? "").Trim(), Vacio(Nit), Vacio(Telefono), Vacio(Contacto), Vacio(DiasVisita), Vacio(Notas));

    private static void Revisar(Dictionary<string, string[]> errores, string campo, string? valor, int maximo)
    {
        if (valor?.Trim().Length > maximo)
            errores[campo] = [$"Máximo {maximo} caracteres."];
    }

    private static string? Vacio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}
