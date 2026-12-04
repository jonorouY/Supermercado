using System.Net;
using Microsoft.Maui.Controls.Shapes;
using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

internal sealed class BarraMovil
{
    private readonly ContentPage _pagina;
    private readonly Grid _raiz;
    private readonly Grid _estructura;
    private readonly Label _servidor = Ui.Etiqueta("", 11, color: EstiloReporte.TextoSobreOscuro);
    private readonly Label _punto = Ui.Etiqueta("●", 10, color: EstiloReporte.TextoSobreOscuro);
    private readonly Func<Task>? _recibir;
    private readonly string _direccion;
    private DateTime? _actualizado;
    private bool? _conectado;
    private Grid? _capa;

    public BarraMovil(ContentPage pagina, Grid raiz, View cuerpo, Func<Task> actualizar, Func<Task>? recibir = null)
    {
        _pagina = pagina;
        _raiz = raiz;
        _recibir = recibir;
        var servidor = App.Api.Servidor;
        _direccion = servidor?.Authority ?? "Servidor";
        var equipo = servidor?.Host ?? _direccion;
        Shell.SetNavBarIsVisible(pagina, false);

        var logo = new Image { Source = "logo_afin.png", WidthRequest = 34, HeightRequest = 34 };
        _servidor.LineBreakMode = LineBreakMode.TailTruncation;
        _servidor.MaxLines = 2;
        var linea = new Grid { ColumnSpacing = 4, ColumnDefinitions =
            { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        linea.Add(_punto, 0);
        linea.Add(_servidor, 1);
        var encabezado = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Etiqueta(pagina.Title, 21, true, Colors.White), linea },
        };
        var recargar = BotonIcono("", Color.FromArgb("#342D28"));
        recargar.ImageSource = "actualizar_movil.png";
        SemanticProperties.SetDescription(recargar, "Actualizar");
        recargar.Clicked += async (_, _) =>
        {
            recargar.IsEnabled = false;
            try { await actualizar(); }
            finally { recargar.IsEnabled = true; }
        };
        var cuenta = BotonIcono(EstiloReporte.Iniciales(App.Api.Usuario?.Nombre ?? ""), Ui.Acento);
        cuenta.CornerRadius = 22;
        cuenta.TextColor = Ui.Oscuro;
        SemanticProperties.SetDescription(cuenta, "Abrir menú de la cuenta");
        cuenta.Clicked += (_, _) => MostrarCuenta(cuenta);

        var barra = new Grid
        {
            BackgroundColor = Ui.Oscuro, Padding = new Thickness(12, 6), ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) },
        };
        barra.Add(logo, 0);
        barra.Add(encabezado, 1);
        barra.Add(recargar, 2);
        barra.Add(cuenta, 3);
        _estructura = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        _estructura.Add(barra, 0, 0);
        _estructura.Add(cuerpo, 0, 1);
        _raiz.Add(_estructura);
        _servidor.Text = equipo;
        SemanticProperties.SetDescription(_servidor, $"Servidor {_direccion}. Conexión por comprobar.");
    }

    public void Actualizado()
    {
        _conectado = true;
        _actualizado = DateTime.Now;
        ActualizarEstado();
    }

    public void RegistrarError(Exception error)
    {
        if (error is ErrorApiException { Estado: HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway })
        {
            _conectado = false;
            ActualizarEstado();
        }
    }

    public bool CerrarMenu()
    {
        if (_capa is not { } capa)
            return false;
        _raiz.Children.Remove(capa);
        _capa = null;
        _estructura.InputTransparent = false;
        return true;
    }

    public static void AjustarBarraDeEstado(bool fondoClaro)
    {
        if (Platform.CurrentActivity?.Window is { } ventana &&
            AndroidX.Core.View.WindowCompat.GetInsetsController(ventana, ventana.DecorView) is { } barras)
            barras.AppearanceLightStatusBars = fondoClaro;
    }

    private void ActualizarEstado()
    {
        var equipo = App.Api.Servidor?.Host ?? _direccion;
        var estado = _conectado == true ? "Conectado" : "Sin conexión";
        var hora = _actualizado is { } fecha ? $" · {fecha:h:mm tt}" : "";
        _punto.TextColor = _conectado == true ? EstiloReporte.VerdeSobreOscuro : EstiloReporte.RojoSobreOscuro;
        _servidor.Text = $"{equipo}{(_conectado == false ? " · Sin conexión" : "")}{hora}";
        SemanticProperties.SetDescription(_servidor, $"{_direccion}. {estado}." +
            (_actualizado is { } ultima ? $" Última actualización {ultima:h:mm tt}." : ""));
    }

    private void MostrarCuenta(Button activador)
    {
        if (CerrarMenu())
            return;
        var usuario = App.Api.Usuario;
        if (usuario is null)
            return;
        var identidad = new HorizontalStackLayout
        {
            Spacing = 9,
            Children =
            {
                EstiloReporte.Persona(usuario.Nombre, Ui.Acento),
                new VerticalStackLayout { Children = { Ui.Etiqueta(usuario.Nombre, 16, true),
                    Ui.Etiqueta(usuario.Rol == Rol.Administrador ? "Administrador" : "Cajero", 12, color: Ui.TextoSuave) } },
            },
        };
        var (estado, color) = _conectado switch
        {
            true => ("Conectado", EstiloReporte.VerdeTexto),
            false => ("Sin conexión", EstiloReporte.RojoTexto),
            null => ("Por comprobar", Ui.TextoSuave),
        };
        var datos = new VerticalStackLayout { Spacing = 2, Children =
            { Ui.Etiqueta("Servidor", 14, true), Ui.Etiqueta(_direccion, 13), Ui.Etiqueta(estado, 12, true, color) } };
        var opciones = new VerticalStackLayout { Spacing = 6, Children = { identidad, EstiloReporte.Separador(), datos } };
        if (_recibir is { } recibir)
            opciones.Add(Opcion("Recibir mercancía", async () => { CerrarMenu(); await recibir(); }));
        opciones.Add(Opcion("Cambiar de servidor", () =>
        {
            MostrarConfirmacion(true);
            return Task.CompletedTask;
        }));
        opciones.Add(Opcion("Cerrar sesión", () =>
        {
            MostrarConfirmacion(false);
            return Task.CompletedTask;
        }, peligro: true));
        var tarjeta = Ui.Tarjeta(opciones, 13);
        tarjeta.WidthRequest = Math.Max(200, Math.Min(280, _pagina.Width - 24));
        tarjeta.Margin = new Thickness(0, 56, 10, 0);
        tarjeta.HorizontalOptions = LayoutOptions.End;
        tarjeta.VerticalOptions = LayoutOptions.Start;
        Colocar(tarjeta, activador);
    }

    private void MostrarConfirmacion(bool cambiar)
    {
        var titulo = cambiar ? "¿Cambiar de servidor?" : "¿Cerrar sesión?";
        var texto = cambiar ? "Se cerrará la sesión para que puedas conectar con otro servidor."
            : "Para entrar de nuevo, usa tu usuario y contraseña. El servidor queda guardado.";
        var cancelar = Opcion("Cancelar", () => { CerrarMenu(); return Task.CompletedTask; });
        var confirmar = Opcion(cambiar ? "Cambiar servidor" : "Cerrar sesión", async () =>
        {
            CerrarMenu();
            if (cambiar)
            {
                await App.Api.OlvidarServidorAsync();
                App.Mostrar(new PaginaConexion());
            }
            else
            {
                await App.SalirAsync();
            }
        }, peligro: true);
        confirmar.BackgroundColor = EstiloReporte.RojoTexto;
        confirmar.TextColor = Colors.White;
        var acciones = new Grid { ColumnSpacing = 6, ColumnDefinitions =
            { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        acciones.Add(cancelar, 0);
        acciones.Add(confirmar, 1);
        var tarjeta = Ui.Tarjeta(new VerticalStackLayout { Spacing = 13, Children =
            { Ui.Etiqueta(titulo, 21, true), Ui.Etiqueta(texto, 14, color: Ui.TextoSuave), acciones } }, 16);
        tarjeta.MaximumWidthRequest = 390;
        tarjeta.Margin = new Thickness(18);
        tarjeta.VerticalOptions = LayoutOptions.Center;
        Colocar(tarjeta);
    }

    private void Colocar(View tarjeta, Button? activador = null)
    {
        CerrarMenu();
        var fondo = new Grid { BackgroundColor = Colors.Black, Opacity = 0.43 };
        var toque = new TapGestureRecognizer();
        toque.Tapped += (_, _) => { CerrarMenu(); activador?.Focus(); };
        fondo.GestureRecognizers.Add(toque);
        _capa = new Grid { ZIndex = 5, Children = { fondo, tarjeta } };
        _estructura.InputTransparent = true;
        _raiz.Add(_capa);
    }

    private static Button Opcion(string texto, Func<Task> accion, bool peligro = false)
    {
        var boton = Ui.BotonTexto(texto);
        boton.TextColor = peligro ? EstiloReporte.RojoTexto : Ui.Texto;
        boton.BackgroundColor = peligro ? EstiloReporte.RojoClaro : Ui.Fondo;
        boton.CornerRadius = 10;
        boton.Padding = new Thickness(5);
        boton.MinimumHeightRequest = 44;
        boton.FontSize = 13;
        boton.Clicked += async (_, _) =>
        {
            boton.IsEnabled = false;
            try { await accion(); }
            finally { boton.IsEnabled = true; }
        };
        return boton;
    }

    private static Button BotonIcono(string texto, Color color) => new()
    {
        Text = texto, Padding = 0, WidthRequest = 44, HeightRequest = 44, CornerRadius = 12,
        BackgroundColor = color, TextColor = Colors.White, FontSize = 14, FontFamily = "OpenSansSemibold",
    };
}
