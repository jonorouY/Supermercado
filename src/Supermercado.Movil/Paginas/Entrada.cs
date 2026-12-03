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
    private readonly Entry _direccion = Ui.Campo("Ejemplo: 192.168.1.10", teclado: Keyboard.Url);
    private readonly Button _conectar = Ui.BotonPrincipal("Conectar");
    private readonly Label _error = Ui.Etiqueta("", 15, color: Ui.Rojo);

    public PaginaConexion()
    {
        BackgroundColor = Ui.Fondo;
        _direccion.Text = App.Api.Servidor is { } anterior ? anterior.Authority : "";
        _direccion.ReturnType = ReturnType.Go;
        _direccion.Completed += async (_, _) => await ConectarAsync();
        _conectar.Clicked += async (_, _) => await ConectarAsync();

        var contenido = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(24, 56, 24, 24) };
        contenido.Add(Ui.Etiqueta("Afin POS", 30, negrita: true));
        contenido.Add(Ui.Etiqueta("Conectar con el servidor", 20, negrita: true).Margen(0, 8, 0, 0));
        contenido.Add(Ui.Etiqueta(
            "El celular debe estar conectado al WiFi del negocio. Escriba la IP del PC principal (el que tiene " +
            "el servidor).", 15, color: Ui.TextoSuave));
        contenido.Add(Ui.Tarjeta(Ui.Etiqueta(
            "¿Dónde la veo? En el PC principal: tecla Windows → escriba cmd → Enter → escriba ipconfig → Enter. " +
            "Es la «Dirección IPv4» (por ejemplo 192.168.1.10).", 14, color: Ui.TextoSuave), 14));
        contenido.Add(_direccion);
        contenido.Add(_error);
        contenido.Add(_conectar);
        Content = new ScrollView { Content = contenido };
    }

    private async Task ConectarAsync()
    {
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

    public PaginaIngreso()
    {
        BackgroundColor = Ui.Fondo;
        _usuario.ReturnType = ReturnType.Next;
        _usuario.Completed += (_, _) => _clave.Focus();
        _clave.ReturnType = ReturnType.Go;
        _clave.Completed += async (_, _) => await IngresarAsync();
        _ingresar.Clicked += async (_, _) => await IngresarAsync();

        var cambiarServidor = Ui.BotonTexto("Cambiar de servidor");
        cambiarServidor.HorizontalOptions = LayoutOptions.Center;
        cambiarServidor.Clicked += async (_, _) =>
        {
            await App.Api.OlvidarServidorAsync();
            App.Mostrar(new PaginaConexion());
        };

        var logo = new Image { Source = "logo_afin.png", WidthRequest = 84, HeightRequest = 84, HorizontalOptions = LayoutOptions.Start };

        var contenido = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(24, 48, 24, 24) };
        contenido.Add(logo);
        contenido.Add(Ui.Etiqueta("Ingresar", 30, negrita: true).Margen(0, 10, 0, 0));
        contenido.Add(Ui.Etiqueta($"Servidor {App.Api.Servidor?.Authority}", 14, color: Ui.TextoSuave));
        contenido.Add(Ui.Etiqueta("Con el mismo usuario y contraseña de la caja.", 15, color: Ui.TextoSuave));
        contenido.Add(_usuario);
        contenido.Add(_clave);
        contenido.Add(_error);
        contenido.Add(_ingresar);
        contenido.Add(cambiarServidor);
        Content = new ScrollView { Content = contenido };
    }

    private async Task IngresarAsync()
    {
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
            await App.Api.IngresarAsync(_usuario.Text, _clave.Text);
            if (App.Api.Usuario is { } usuario && App.MotivoSinAcceso(usuario) is { } motivo)
            {
                await App.Api.SalirAsync();
                _error.Text = motivo;
                return;
            }
            App.Mostrar(new AppShell());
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
