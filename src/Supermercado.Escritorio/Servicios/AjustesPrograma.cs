using System.Windows;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Ajustes del programa que leen varias pantallas de esta caja. Los guarda el servidor (F10 → Ajustes del
/// programa); la ventana principal los trae al abrir la caja y cada vez que se guardan los ajustes.
/// Las pantallas los leen al abrirse (en XAML con x:Static), así que un cambio se ve la próxima vez que se abren.
/// </summary>
public static class AjustesPrograma
{
    /// <summary>
    /// False si el negocio no cobra IVA: el IVA no se muestra en ninguna parte (productos, búsqueda, venta,
    /// tiquete y reportes) y las ventas se guardan sin IVA.
    /// </summary>
    public static bool CobraIva { get; set; } = true;

    /// <summary>Para lo que solo se ve si el negocio cobra IVA (columnas, filtros, campos).</summary>
    public static Visibility VerIva => CobraIva ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Ancho de la columna IVA de las listas de productos: desaparece si el negocio no cobra IVA.</summary>
    public static GridLength AnchoColumnaIva => CobraIva ? new GridLength(0.7, GridUnitType.Star) : new GridLength(0);

    /// <summary>Ancho de la columna IVA de la búsqueda de productos (F2).</summary>
    public static GridLength AnchoColumnaIvaBusqueda => CobraIva ? new GridLength(0.9, GridUnitType.Star) : new GridLength(0);
}
