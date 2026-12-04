namespace Supermercado.Contratos.Usuarios;

/// <summary>
/// Tareas de administrador que se le pueden dar a un cajero sin hacerlo administrador. Un administrador puede todo.
/// Se guardan juntas como un número (cada una es un bit).
/// IMPORTANTE: no cambie el valor de uno que ya exista, porque se guarda en la base de datos.
/// </summary>
[Flags]
public enum Permiso
{
    Ninguno = 0,

    /// <summary>Crear, modificar y desactivar productos, sus existencias, las categorías e importar desde Excel.</summary>
    Productos = 1,

    /// <summary>Anular ventas ya cobradas.</summary>
    AnularVentas = 2,

    /// <summary>Dar descuentos por encima del tope del cajero y vender productos comunes sin pedir la clave de un administrador.</summary>
    Descuentos = 4,

    /// <summary>Fiar por encima del cupo y cambiar el cupo de crédito de los clientes.</summary>
    Fiar = 8,

    /// <summary>Registrar retiros, gastos e ingresos de dinero en la caja.</summary>
    DineroCaja = 16,

    /// <summary>Ver los reportes de ventas, ganancia y cierres.</summary>
    Reportes = 32,

    /// <summary>Administrar los proveedores.</summary>
    Proveedores = 64,

    /// <summary>Definir cuánto efectivo hay al abrir el turno.</summary>
    DefinirBaseInicial = 128,
}

public static class Permisos
{
    /// <summary>Todos los permisos que existen, en el orden en que se muestran, con su nombre y explicación.</summary>
    public static readonly IReadOnlyList<(Permiso Permiso, string Nombre, string Detalle)> Todos =
    [
        (Permiso.Productos, "Productos e inventario", "Crear y modificar productos, precios, existencias y categorías"),
        (Permiso.AnularVentas, "Anular ventas", "Anular una venta ya cobrada del turno"),
        (Permiso.Descuentos, "Descuentos y productos comunes", "Dar descuentos mayores al tope y vender productos comunes sin pedir clave"),
        (Permiso.Fiar, "Fiar y cupos", "Fiar por encima del cupo y cambiar el cupo de los clientes"),
        (Permiso.DineroCaja, "Retiros y gastos", "Registrar retiros, gastos e ingresos de dinero"),
        (Permiso.Reportes, "Reportes", "Ver ventas, ganancia y cierres de caja"),
        (Permiso.Proveedores, "Proveedores", "Ver y modificar los proveedores"),
        (Permiso.DefinirBaseInicial, "Base inicial de caja", "Indicar el efectivo al abrir un turno sin pedir la clave de un administrador"),
    ];

    /// <summary>Todos juntos.</summary>
    public static readonly Permiso Completos = Todos.Aggregate(Permiso.Ninguno, (a, p) => a | p.Permiso);

    /// <summary>Quita bits que no corresponden a ningún permiso.</summary>
    public static Permiso Limpiar(Permiso permisos) => permisos & Completos;

    /// <summary>True si el usuario puede hacer la tarea: los administradores pueden todo.</summary>
    public static bool Puede(Rol rol, Permiso permisos, Permiso permiso) =>
        rol == Rol.Administrador || (permisos & permiso) == permiso;

    /// <summary>True si el usuario puede hacer la tarea.</summary>
    public static bool Puede(this UsuarioDto usuario, Permiso permiso) => Puede(usuario.Rol, usuario.Permisos, permiso);
}
