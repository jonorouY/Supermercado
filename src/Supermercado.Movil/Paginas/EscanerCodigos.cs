using Microsoft.Maui.Controls.Shapes;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace Supermercado.Movil.Paginas;

/// <summary>Hoja de cámara compartida por el catálogo, la edición y la recepción.</summary>
internal sealed class EscanerCodigos : Grid
{
    private readonly CameraBarcodeReaderView _camara = new()
    {
        CameraLocation = CameraLocation.Rear,
        Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormats.OneDimensional,
            AutoRotate = true,
            TryHarder = true,
        },
    };
    private readonly TaskCompletionSource<(string? Codigo, bool Escribir)> _resultado =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private EscanerCodigos()
    {
        ZIndex = 10;
        BackgroundColor = Colors.Black.WithAlpha(0.55f);
        _camara.BarcodesDetected += Detectar;

        var cerrar = Ui.BotonTexto("×");
        cerrar.TextColor = Ui.Texto;
        cerrar.FontSize = 24;
        cerrar.MinimumWidthRequest = 44;
        cerrar.MinimumHeightRequest = 44;
        SemanticProperties.SetDescription(cerrar, "Cerrar escáner");
        cerrar.Clicked += (_, _) => Completar();
        var titulo = Ui.Etiqueta("Escanear código", 19, negrita: true);
        titulo.VerticalOptions = LayoutOptions.Center;
        var cabecera = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        cabecera.Add(titulo, 0);
        cabecera.Add(cerrar, 1);

        var vista = Ui.Tarjeta(_camara, 0);
        vista.HeightRequest = 174;
        vista.BackgroundColor = Ui.Oscuro;
        vista.Stroke = Ui.Oscuro;
        var enfocar = new TapGestureRecognizer();
        enfocar.Tapped += (_, _) => _camara.AutoFocus();
        vista.GestureRecognizers.Add(enfocar);

        var escribir = Ui.BotonTexto("Escribir código");
        escribir.TextColor = Ui.Texto;
        escribir.Clicked += (_, _) => Completar(escribir: true);
        var acciones = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Center };
        if (Android.App.Application.Context.PackageManager?.HasSystemFeature(
            Android.Content.PM.PackageManager.FeatureCameraFlash) == true)
        {
            var luz = Ui.BotonTexto("Linterna");
            luz.TextColor = Ui.Texto;
            luz.Clicked += (_, _) =>
            {
                _camara.IsTorchOn = !_camara.IsTorchOn;
                luz.Text = _camara.IsTorchOn ? "Apagar luz" : "Linterna";
            };
            acciones.Add(luz);
        }
        acciones.Add(escribir);

        var texto = Ui.Etiqueta("Encuadre el código completo. Toque la cámara para enfocar.", 13, color: Ui.TextoSuave);
        texto.HorizontalTextAlignment = TextAlignment.Center;
        var contenido = new VerticalStackLayout { Spacing = 8, Children = { cabecera, vista, texto, acciones } };
        Add(new Border
        {
            Padding = new Thickness(16, 10, 16, 12),
            VerticalOptions = LayoutOptions.End,
            BackgroundColor = Ui.Superficie,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(22, 22, 0, 0) },
            Content = contenido,
        });
    }

    public static async Task<string?> LeerAsync(ContentPage pagina, Grid superficie, Entry entrada)
    {
        entrada.Unfocus();
        try
        {
            if (BarcodeScanning.IsSupported)
            {
                var permiso = await Permissions.CheckStatusAsync<Permissions.Camera>();
                if (permiso != PermissionStatus.Granted)
                    permiso = await Permissions.RequestAsync<Permissions.Camera>();
                if (permiso == PermissionStatus.Granted && pagina.Window is not null)
                    return await MostrarAsync(pagina, superficie, entrada);
            }
        }
        catch (PermissionException)
        {
        }

        await pagina.DisplayAlertAsync("Cámara no disponible", "Permita el acceso en Android o escriba el código de barras.", "Aceptar");
        entrada.Focus();
        return null;
    }

    public static bool CerrarEn(Grid superficie)
    {
        if (superficie.Children.OfType<EscanerCodigos>().FirstOrDefault() is not { } escaner)
            return false;
        escaner.Completar();
        return true;
    }

    private static async Task<string?> MostrarAsync(ContentPage pagina, Grid superficie, Entry entrada)
    {
        var escaner = new EscanerCodigos();
        var contenido = superficie.Children.OfType<View>().First();
        var transparencia = contenido.InputTransparent;
        var mostrarPestanas = Shell.GetTabBarIsVisible(pagina);
        contenido.InputTransparent = true;
        Shell.SetTabBarIsVisible(pagina, false);
        superficie.Add(escaner);
        (string? Codigo, bool Escribir) resultado;
        try
        {
            resultado = await escaner._resultado.Task;
        }
        finally
        {
            escaner._camara.IsDetecting = false;
            escaner._camara.IsTorchOn = false;
            escaner._camara.BarcodesDetected -= escaner.Detectar;
            superficie.Remove(escaner);
            contenido.InputTransparent = transparencia;
            Shell.SetTabBarIsVisible(pagina, mostrarPestanas);
        }

        if (resultado.Escribir)
            entrada.Focus();
        return resultado.Codigo;
    }

    private void Detectar(object? sender, BarcodeDetectionEventArgs e)
    {
        var codigo = e.Results.FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(codigo))
            MainThread.BeginInvokeOnMainThread(() => Completar(codigo));
    }

    private void Completar(string? codigo = null, bool escribir = false) => _resultado.TrySetResult((codigo, escribir));
}
