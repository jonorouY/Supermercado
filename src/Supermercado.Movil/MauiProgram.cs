using System.Globalization;
using ZXing.Net.Maui.Controls;

namespace Supermercado.Movil;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Pesos colombianos y fechas en español, como en la caja ("$ 12.500", "2 de diciembre"),
        // aunque el celular esté en otro idioma.
        var colombia = CultureInfo.GetCultureInfo("es-CO");
        CultureInfo.DefaultThreadCurrentCulture = colombia;
        CultureInfo.DefaultThreadCurrentUICulture = colombia;
        CultureInfo.CurrentCulture = colombia;
        CultureInfo.CurrentUICulture = colombia;

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureFonts(fuentes =>
            {
                fuentes.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fuentes.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });
        return builder.Build();
    }
}
