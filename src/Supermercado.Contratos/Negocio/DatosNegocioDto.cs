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
/// <param name="DescuentoMaximoCajero">
/// Máximo descuento (en % de cada producto) que un cajero puede dar solo. Si da más, un administrador
/// debe autorizarlo con su clave. 0 = todo descuento necesita autorización.
/// </param>
/// <param name="CobraIva">
/// True (lo normal): el negocio es responsable de IVA; el tiquete lo discrimina y la ganancia se calcula sin él.
/// False: el negocio no cobra IVA (no responsable); las ventas se guardan sin IVA y el tiquete no lo muestra.
/// </param>
public sealed record DatosNegocioDto(
    string Nombre,
    string? RazonSocial = null,
    string? Nit = null,
    string? Direccion = null,
    string? Ciudad = null,
    string? Telefono = null,
    string? Encabezado = null,
    string? MensajePie = null,
    decimal DescuentoMaximoCajero = DatosNegocioDto.DescuentoMaximoPorDefecto,
    Productos.FormatoBalanza? Balanza = null,
    bool CobraIva = true)
{
    /// <summary>Formato de las etiquetas de la balanza (el común si no se ha configurado).</summary>
    public Productos.FormatoBalanza FormatoBalanza => Balanza ?? Productos.FormatoBalanza.PorDefecto;

    public const int MaximoCorto = 100;
    public const int MaximoLargo = 500;

    /// <summary>Tope de descuento del cajero mientras el administrador no ponga otro.</summary>
    public const decimal DescuentoMaximoPorDefecto = 10m;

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

        if (DescuentoMaximoCajero < 0 || DescuentoMaximoCajero > 100)
            errores[nameof(DescuentoMaximoCajero)] = ["El descuento máximo del cajero debe estar entre 0 y 100 %."];
        else if (decimal.Round(DescuentoMaximoCajero, 2) != DescuentoMaximoCajero)
            errores[nameof(DescuentoMaximoCajero)] = ["El descuento máximo puede tener máximo 2 decimales."];

        if (Balanza is not null)
            foreach (var (campo, mensajes) in Balanza.Validar())
                errores["Balanza." + campo] = mensajes;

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
        RecortarLineas(MensajePie),
        DescuentoMaximoCajero,
        Balanza is null ? null : Balanza with { Prefijo = Balanza.Prefijo?.Trim() ?? "" },
        CobraIva);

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
