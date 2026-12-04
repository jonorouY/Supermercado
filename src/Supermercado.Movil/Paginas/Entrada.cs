using Microsoft.Maui.Controls.Shapes;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

/// <summary>Lo primero que se ve: el logo mientras se carga lo guardado (servidor y sesión).</summary>
public sealed class PaginaArranque : ContentPage
{
    public PaginaArranque()
    {
        BackgroundColor = Ui.Oscuro;
        var contenido = new VerticalStackLayout { Spacing = 18, VerticalOptions = LayoutOptions.Center };
        contenido.Add(new Image { Source = "logo_afin.png", WidthRequest = 110, HeightRequest = 110 });
        contenido.Add(new ActivityIndicator { IsRunning = true, Color = Ui.Acento });
        Content = contenido;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await App.IrAlInicioAsync();
    }
}

/// <summary>Primera vez: escribir la IP del PC principal (donde está el servidor).</summary>
public sealed class PaginaConexion : ContentPage
{
    private readonly Entry _direccion = Ui.Campo("192.168.1.10", teclado: Keyboard.Url);
    private readonly Button _conectar = Ui.BotonPrincipal("Conectar");
    private readonly Label _error = Ui.Etiqueta("", 15, color: Ui.Rojo);
    private readonly Label _red = Ui.Etiqueta("", 13, true);
    private readonly Border _estadoRed;

    public PaginaConexion()
    {
        BackgroundColor = Ui.Fondo;
        _estadoRed = Ui.Tarjeta(_red, 11);
        _direccion.Text = App.Api.Servidor is { } anterior ? anterior.Authority : "";
        _direccion.ReturnType = ReturnType.Go;
        _direccion.Completed += async (_, _) => await ConectarAsync();
        _conectar.Clicked += async (_, _) => await ConectarAsync();

        var contenido = DisenoEntrada.Formulario("Conectar con el servidor", "Escribe la IP del PC principal del negocio.");
        contenido.Add(_estadoRed);
        contenido.Add(DisenoEntrada.Campo("IP del PC principal", _direccion));
        contenido.Add(Ui.Etiqueta($"Puerto habitual {ClienteMovil.PuertoPorDefecto}", 12, color: Ui.TextoSuave));
        contenido.Add(DisenoEntrada.Error(_error));
        contenido.Add(_conectar);
        var pasos = Ui.Etiqueta("En el PC principal, abre cmd y escribe ipconfig. Busca la línea «Dirección IPv4».",
            13, color: Ui.TextoSuave);
        pasos.IsVisible = false;
        var ayuda = Ui.BotonTexto("¿Dónde veo la IP?");
        ayuda.HorizontalOptions = LayoutOptions.Start;
        ayuda.TextColor = Ui.Texto;
        ayuda.Clicked += (_, _) => pasos.IsVisible = !pasos.IsVisible;
        var bloque = Ui.Tarjeta(new VerticalStackLayout { Children = { ayuda, pasos } }, 9);
        bloque.BackgroundColor = Ui.Fondo;
        contenido.Add(bloque);
        Content = DisenoEntrada.Pagina(contenido, ingreso: false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        ActualizarRed();
        Connectivity.Current.ConnectivityChanged += CambioRed;
    }

    protected override void OnDisappearing()
    {
        Connectivity.Current.ConnectivityChanged -= CambioRed;
        base.OnDisappearing();
    }

    private void CambioRed(object? sender, ConnectivityChangedEventArgs args) => Dispatcher.Dispatch(ActualizarRed);

    private void ActualizarRed()
    {
        var wifi = Connectivity.Current.ConnectionProfiles.Contains(ConnectionProfile.WiFi);
        _red.Text = wifi ? "●  Conectado al Wi-Fi" : "Conecta el celular al Wi-Fi del negocio";
        _red.TextColor = wifi ? EstiloReporte.VerdeTexto : EstiloReporte.AmarilloTexto;
        _estadoRed.BackgroundColor = wifi ? EstiloReporte.VerdeClaro : EstiloReporte.AmarilloClaro;
        _estadoRed.StrokeThickness = 0;
    }

    private async Task ConectarAsync()
    {
        if (!_conectar.IsEnabled)
            return;
        _error.Text = "";
        if (ClienteMovil.LeerDireccion(_direccion.Text ?? "") is not { } servidor)
        {
            _error.Text = "Escriba la IP del PC principal, por ejemplo 192.168.1.10";
            return;
        }

        _conectar.IsEnabled = false;
        _conectar.Text = "Buscando el servidor...";
        try
        {
            await App.Api.ConectarAsync(servidor);
            App.Mostrar(new PaginaIngreso());
        }
        catch (ErrorApiException ex)
        {
            _error.Text = ex.Message;
        }
        finally
        {
            _conectar.IsEnabled = true;
            _conectar.Text = "Conectar";
        }
    }
}

/// <summary>Ingresar con el mismo usuario y contraseña de la caja.</summary>
public sealed class PaginaIngreso : ContentPage
{
    private readonly Entry _usuario = Ui.Campo("Usuario");
    private readonly Entry _clave = Ui.Campo("Contraseña", esClave: true);
    private readonly Button _ingresar = Ui.BotonPrincipal("Ingresar");
    private readonly Label _error = Ui.Etiqueta("", 15, color: Ui.Rojo);
    private readonly CheckBox _recordar = new() { Color = Ui.AcentoFuerte, HeightRequest = 44 };
    private readonly string _preferencia;

    /// <summary>
    /// El usuario se escribe (o se recuerda solo en este celular). El servidor nunca entrega la lista de usuarios
    /// a quien no ha iniciado sesión.
    /// </summary>
    public PaginaIngreso()
    {
        BackgroundColor = Ui.Fondo;
        _preferencia = $"usuario_recordado_{App.Api.Servidor?.Authority}";
        var recordado = Preferences.Default.Get(_preferencia, "");
        _recordar.IsChecked = recordado.Length > 0;
        _usuario.Text = recordado;
        _usuario.ReturnType = ReturnType.Next;
        _usuario.Completed += (_, _) => _clave.Focus();
        _clave.ReturnType = ReturnType.Go;
        _clave.Completed += async (_, _) => await IngresarAsync();
        _ingresar.Clicked += async (_, _) => await IngresarAsync();

        var cambiarServidor = Ui.BotonTexto("Cambiar");
        cambiarServidor.TextColor = Color.FromArgb("#9A4628");
        SemanticProperties.SetDescription(cambiarServidor, "Cambiar de servidor");
        cambiarServidor.Clicked += async (_, _) =>
        {
            if (!_ingresar.IsEnabled)
                return;
            await App.Api.OlvidarServidorAsync();
            App.Mostrar(new PaginaConexion());
        };

        var servidor = Ui.Etiqueta($"●  Servidor {App.Api.Servidor?.Authority}", 13, true, EstiloReporte.VerdeTexto);
        servidor.VerticalOptions = LayoutOptions.Center;
        var estado = Ui.Tarjeta(DisenoEntrada.Fila(servidor, cambiarServidor), 6);
        estado.BackgroundColor = EstiloReporte.VerdeClaro;
        estado.StrokeThickness = 0;
        var contenido = DisenoEntrada.Formulario("Ingresar", "Usa el mismo usuario y contraseña de la caja.");
        contenido.Add(estado);
        if (recordado.Length > 0)
        {
            var reciente = Ui.Pastilla(recordado);
            Ui.Marcar(reciente, false);
            reciente.HorizontalOptions = LayoutOptions.Start;
            reciente.Clicked += (_, _) => { _usuario.Text = recordado; _clave.Focus(); };
            contenido.Add(new VerticalStackLayout
            {
                Spacing = 4, Children = { Ui.Etiqueta("Usuario recordado", 13, true, Ui.TextoSuave), reciente },
            });
        }
        contenido.Add(DisenoEntrada.Campo("Usuario", _usuario));
        var ver = Ui.BotonTexto("Ver");
        ver.TextColor = Ui.TextoSuave;
        SemanticProperties.SetDescription(ver, "Mostrar contraseña");
        ver.Clicked += (_, _) =>
        {
            _clave.IsPassword = !_clave.IsPassword;
            ver.Text = _clave.IsPassword ? "Ver" : "Ocultar";
            SemanticProperties.SetDescription(ver, _clave.IsPassword ? "Mostrar contraseña" : "Ocultar contraseña");
        };
        contenido.Add(DisenoEntrada.Campo("Contraseña", _clave, ver));
        var etiquetaRecordar = Ui.Etiqueta("Recordar usuario en este celular", 13);
        etiquetaRecordar.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(_recordar, etiquetaRecordar.Text);
        _recordar.CheckedChanged += (_, e) =>
        {
            if (!e.Value)
                Preferences.Default.Remove(_preferencia);
        };
        contenido.Add(new HorizontalStackLayout { Spacing = 5, Children = { _recordar, etiquetaRecordar } });
        contenido.Add(DisenoEntrada.Error(_error));
        contenido.Add(_ingresar);
        Content = DisenoEntrada.Pagina(contenido, ingreso: true);
    }

    private async Task IngresarAsync()
    {
        if (!_ingresar.IsEnabled)
            return;
        _error.Text = "";
        if (string.IsNullOrWhiteSpace(_usuario.Text) || string.IsNullOrEmpty(_clave.Text))
        {
            _error.Text = "Escriba el usuario y la contraseña.";
            return;
        }

        _ingresar.IsEnabled = false;
        _ingresar.Text = "Ingresando...";
        try
        {
            var usuario = await App.Api.IngresarAsync(_usuario.Text, _clave.Text);
            if (AccesoMovil.MotivoSinAcceso(usuario) is { } motivo)
            {
                await App.Api.SalirAsync();
                _error.Text = motivo;
                return;
            }
            if (_recordar.IsChecked)
                Preferences.Default.Set(_preferencia, usuario.NombreUsuario);
            App.Mostrar(new AppShell(usuario));
        }
        catch (ErrorApiException ex)
        {
            _error.Text = ex.Message;
            _clave.Text = "";
        }
        finally
        {
            _ingresar.IsEnabled = true;
            _ingresar.Text = "Ingresar";
        }
    }
}

internal static class DisenoEntrada
{
    public static View Pagina(View formulario, bool ingreso)
    {
        var marca = new HorizontalStackLayout { Spacing = 12 };
        marca.Add(new Image { Source = "logo_afin.png", WidthRequest = 54, HeightRequest = 54 });
        var titulo = Ui.Etiqueta("", 30, true, Colors.White);
        titulo.FormattedText = new FormattedString
        {
            Spans = { new Span { Text = "Afin ", TextColor = Colors.White }, new Span { Text = "POS", TextColor = Ui.Acento } },
        };
        marca.Add(new VerticalStackLayout
        {
            Children = { titulo, Ui.Etiqueta("App del negocio", 13, color: EstiloReporte.TextoSobreOscuro) },
        });
        var pasos = new HorizontalStackLayout { Spacing = 7, VerticalOptions = LayoutOptions.Center };
        pasos.Add(Paso(ingreso ? "✓" : "1", ingreso));
        pasos.Add(Ui.Etiqueta("Conectar", 13, true, Colors.White).Margen(0, 2, 5, 0));
        pasos.Add(new BoxView { Color = Color.FromArgb("#5C5049"), HeightRequest = 1, WidthRequest = 19, VerticalOptions = LayoutOptions.Center });
        pasos.Add(Paso("2", !ingreso));
        pasos.Add(Ui.Etiqueta("Ingresar", 13, true, ingreso ? Colors.White : EstiloReporte.TextoSobreOscuro).Margen(0, 2, 0, 0));
        var cabecera = new VerticalStackLayout
        {
            Padding = new Thickness(22, 24, 22, 47), Spacing = 18, BackgroundColor = Ui.Oscuro,
            Children = { marca, pasos },
        };
        var tarjeta = Ui.Tarjeta(formulario, 17);
        tarjeta.StrokeShape = new RoundRectangle { CornerRadius = 24 };
        tarjeta.Margin = new Thickness(13, -25, 13, 24);
        return new ScrollView { BackgroundColor = Ui.Fondo, Content = new VerticalStackLayout { Children = { cabecera, tarjeta } } };
    }

    public static VerticalStackLayout Formulario(string titulo, string indicacion) => new()
    {
        Spacing = 10,
        Children = { Ui.Etiqueta(titulo, 25, true), Ui.Etiqueta(indicacion, 14, color: Ui.TextoSuave) },
    };

    public static View Campo(string nombre, Entry entrada, View? accion = null, Color? fondo = null)
    {
        SemanticProperties.SetDescription(entrada, nombre);
        entrada.HeightRequest = 47;
        entrada.FontSize = 16;
        entrada.BackgroundColor = Colors.Transparent;
        entrada.HandlerChanged += (_, _) =>
        {
            if (entrada.Handler?.PlatformView is Android.Widget.EditText vista)
                vista.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
        };
        var borde = Ui.Tarjeta(accion is null ? entrada : Fila(entrada, accion), 0);
        if (fondo is not null)
            borde.BackgroundColor = fondo;
        borde.Padding = new Thickness(9, 0);
        entrada.Focused += (_, _) => borde.Stroke = Ui.Oscuro;
        entrada.Unfocused += (_, _) => borde.Stroke = Ui.Borde;
        return new VerticalStackLayout { Spacing = 4, Children = { Ui.Etiqueta(nombre, 13, true), borde } };
    }

    public static Grid Fila(View izquierda, View derecha)
    {
        var fila = new Grid { ColumnSpacing = 5, ColumnDefinitions =
            { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        fila.Add(izquierda, 0);
        fila.Add(derecha, 1);
        return fila;
    }

    public static Label Error(Label etiqueta)
    {
        etiqueta.IsVisible = false;
        etiqueta.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Label.Text))
                etiqueta.IsVisible = !string.IsNullOrEmpty(etiqueta.Text);
        };
        return etiqueta;
    }

    private static Border Paso(string numero, bool inactivo)
    {
        var texto = Ui.Etiqueta(numero, 12, true, inactivo ? Colors.White : Ui.Oscuro);
        texto.HorizontalTextAlignment = texto.VerticalTextAlignment = TextAlignment.Center;
        return new Border
        {
            WidthRequest = 23, HeightRequest = 23, StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = inactivo ? Color.FromArgb("#5C5049") : Ui.Acento,
            Content = texto,
        };
    }
}
