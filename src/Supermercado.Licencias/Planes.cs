using Supermercado.Contratos.Licencias;

namespace Supermercado.Licencias;

/// <summary>
/// Planes de venta predefinidos. Al emitir una licencia se puede usar uno de estos
/// o escoger los módulos uno por uno.
/// </summary>
public static class Planes
{
    public const string Local = "Local";
    public const string Prueba = "Prueba";
    public const int DiasDePrueba = 30;

    /// <summary>Lo que funciona cuando no hay licencia instalada (o está vencida / dañada).</summary>
    public static readonly IReadOnlyList<Modulo> SinLicencia =
        [Modulo.Productos, Modulo.Ventas, Modulo.Caja];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<Modulo>> Predefinidos =
        new Dictionary<string, IReadOnlyList<Modulo>>(StringComparer.OrdinalIgnoreCase)
        {
            [Local] = Enum.GetValues<Modulo>().Where(modulo => modulo != Modulo.FacturacionElectronica).ToArray(),
            ["Basico"] = [Modulo.Productos, Modulo.Ventas, Modulo.Caja, Modulo.Inventario],
            ["Estandar"] =
            [
                Modulo.Productos, Modulo.Ventas, Modulo.Caja, Modulo.Inventario,
                Modulo.Clientes, Modulo.Proveedores, Modulo.Reportes, Modulo.VariasCajas,
            ],
            ["Premium"] = Enum.GetValues<Modulo>(),
        };
}
