using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace Supermercado.Escritorio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Precios y fechas en formato colombiano ($ 2.800, 30/11/2026) en todas las ventanas.
        var cultura = new CultureInfo("es-CO");
        CultureInfo.DefaultThreadCurrentCulture = cultura;
        CultureInfo.DefaultThreadCurrentUICulture = cultura;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(cultura.IetfLanguageTag)));

        base.OnStartup(e);
    }
}
