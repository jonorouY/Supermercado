using Supermercado.Contratos.Licencias;

namespace Supermercado.Licencias;

/// <summary>
/// Planes de venta predefinidos. Al emitir una licencia se puede usar uno de estos
/// o escoger los módulos uno por uno.
/// </summary>
public static class Planes
{
    /// <summary>Lo que funciona cuando no hay licencia instalada (o está vencida / dañada).</summary>
    public static readonly IReadOnlyList<Modulo> SinLicencia =
        [Modulo.Productos, Modulo.Ventas, Modulo.Caja];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<Modulo>> Predefinidos =
        new Dictionary<string, IReadOnlyList<Modulo>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Basico"] = [Modulo.Productos, Modulo.Ventas, Modulo.Caja, Modulo.Inventario],
            ["Estandar"] =
            [
                Modulo.Productos, Modulo.Ventas, Modulo.Caja, Modulo.Inventario,
                Modulo.Clientes, Modulo.Proveedores, Modulo.Reportes, Modulo.VariasCajas,
            ],
            ["Premium"] = Enum.GetValues<Modulo>(),
        };
}
