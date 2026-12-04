using System.Globalization;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Pide usuario y contraseña. Se usa al abrir la caja (pantalla completa, con la marca a la izquierda)
/// y también para que un administrador autorice algo en la caja de un cajero (solo la
/// tarjeta, en una ventana pequeña).
/// </summary>
public partial class VentanaIngreso : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private readonly bool _soloAdministrador;
    private readonly DispatcherTimer? _reloj;
    private bool _ocupado;

    /// <param name="soloAdministrador">True para pedir la autorización de un administrador.</param>
    /// <param name="motivo">Para qué se pide la autorización (se muestra en la ventana).</param>
    public VentanaIngreso(ClienteApi api, int numeroCaja, bool soloAdministrador = false, string? motivo = null)
    {
        InitializeComponent();
        _api = api;
        _numeroCaja = numeroCaja;
        _soloAdministrador = soloAdministrador;

        if (soloAdministrador)
        {
            // Ventana pequeña: solo la tarjeta, sin la marca.
            Title = "Autorización de administrador";
            WindowState = WindowState.Normal;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            MinWidth = MinHeight = 0;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            PanelMarca.Visibility = Visibility.Collapsed;
            ColumnaMarca.Width = new GridLength(0);
            Tarjeta.Width = 500;
            Tarjeta.Margin = new Thickness(20);
            Tarjeta.Effect = null;

            TextoTitulo.Text = "Autorización de administrador";
            TextoTitulo.FontSize = 28;
            TextoDetalle.Text = (motivo is null ? "" : motivo + "\n") + "Un administrador debe escribir su usuario y contraseña.";
            TextoIngresar.Text = "Autorizar";
            TextoCancelar.Text = "Cancelar";
        }
        else
        {
            TextoDetalle.Text = $"Caja {numeroCaja} · Servidor {api.Servidor.Authority}";
            TextoCaja.Text = $"Caja {numeroCaja}";
            TextoServidor.Text = $"Servidor {api.Servidor.Authority}";

            _reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            _reloj.Tick += async (_, _) => await ActualizarEstadoAsync();

        }
    }

    private void DistribucionIngreso_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_soloAdministrador)
            return;

        var bajo = e.NewSize.Height < 650;
        var mostrarMarca = e.NewSize.Width >= 1050;
        PanelMarca.Visibility = mostrarMarca ? Visibility.Visible : Visibility.Collapsed;
        ColumnaMarca.Width = mostrarMarca ? new GridLength(0.75, GridUnitType.Star) : new GridLength(0);
        Tarjeta.Padding = bajo ? new Thickness(28, 18, 28, 18) : new Thickness(48, 38, 48, 38);
        Tarjeta.Margin = bajo ? new Thickness(20, 8, 20, 8) : new Thickness(24);
        TextoTitulo.FontSize = bajo ? 28 : 36;
        EtiquetaUsuario.Margin = EtiquetaClave.Margin = new Thickness(0, bajo ? 9 : 20, 0, bajo ? 4 : 8);
        CajaUsuario.Height = CajaClave.Height = CajaClaveVisible.Height = bajo ? 40 : 58;
        BotonIngresar.Height = bajo ? 44 : 66;
        BotonIngresar.Margin = new Thickness(0, bajo ? 12 : 22, 0, 0);
        BotonCancelar.Height = bajo ? 36 : 54;
        BotonCancelar.Margin = new Thickness(0, bajo ? 6 : 16, 0, 0);
    }
    /// <summary>La sesión del usuario que ingresó.</summary>
    public SesionDto? Sesion { get; private set; }

    /// <summary>
    /// La contraseña escrita, para no tener que pedirla otra vez si el usuario debe cambiarla ya mismo.
    /// </summary>
    public string ClaveEscrita { get; private set; } = "";

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaUsuario.ApplyTemplate();
        if (CajaUsuario.Template.FindName("PART_EditableTextBox", CajaUsuario) is TextBox entrada)
            entrada.MaxLength = 30;
        MostrarRecientes();
        if (CajaUsuario.Text.Length > 0)
            EnfocarClave();
        else
            CajaUsuario.Focus();
        RevisarMayusculas();

        if (_reloj is not null)
        {
            _reloj.Start();
            await ActualizarEstadoAsync();
        }
    }

    private void Window_Closed(object? sender, EventArgs e) => _reloj?.Stop();

    /// <summary>La fecha y si el servidor responde (abajo a la izquierda).</summary>
    private async Task ActualizarEstadoAsync()
    {
        var ahora = DateTime.Now;
        var fecha = ahora.ToString("dddd d 'de' MMMM 'de' yyyy", Colombia);
        TextoFecha.Text = char.ToUpper(fecha[0], Colombia) + fecha[1..] + " · " + ahora.ToString("h:mm tt", Colombia);

        var conectado = await _api.ServidorDisponibleAsync();
        PuntoConexion.Fill = (Brush)FindResource(conectado ? "Exito" : "Rojo");
        TextoConexion.Foreground = conectado ? new SolidColorBrush(Color.FromRgb(0x4A, 0xD6, 0x80)) : new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
        TextoConexion.Text = conectado ? "Conectado" : "Sin conexión";
    }

    /// <summary>
    /// La lista solo trae los usuarios que ya ingresaron en esta caja (se guardan en este PC). El servidor nunca
    /// entrega la lista de usuarios a quien no ha iniciado sesión. Al autorizar no se muestra ninguno.
    /// </summary>
    private void MostrarRecientes()
    {
        var recientes = _soloAdministrador ? [] : UsuariosRecientes.Leer();
        CajaUsuario.ItemsSource = recientes;
        if (recientes.Count > 0 && CajaUsuario.Text.Length == 0)
            CajaUsuario.Text = recientes[0];
    }

    private void Usuario_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.RemovedItems.Count == 0 && e.AddedItems.Count == 0)
            return;
        CajaClave?.Clear();
        CajaClaveVisible?.Clear();
        if (TextoError is not null)
            TextoError.Text = "";
    }

    private void Usuario_DropDownClosed(object? sender, EventArgs e)
    {
        if (CajaUsuario.SelectedItem is not null)
            EnfocarClave();
    }

    // ───────────────────────────── Contraseña ─────────────────────────────

    private bool ClaveVisible => CajaClaveVisible.Visibility == Visibility.Visible;

    private string Clave => ClaveVisible ? CajaClaveVisible.Text : CajaClave.Password;

    /// <summary>"Ver": muestra la contraseña escrita (o la vuelve a ocultar).</summary>
    private void Ver_Click(object sender, RoutedEventArgs e)
    {
        if (ClaveVisible)
        {
            CajaClave.Password = CajaClaveVisible.Text;
            CajaClaveVisible.Visibility = Visibility.Collapsed;
            CajaClave.Visibility = Visibility.Visible;
            TextoVer.Text = "Ver";
            IconoVer.Text = "";
        }
        else
        {
            CajaClaveVisible.Text = CajaClave.Password;
            CajaClave.Visibility = Visibility.Collapsed;
            CajaClaveVisible.Visibility = Visibility.Visible;
            TextoVer.Text = "Ocultar";
            IconoVer.Text = "";
        }
        EnfocarClave();
    }

    private void EnfocarClave()
    {
        if (ClaveVisible)
        {
            CajaClaveVisible.Focus();
            CajaClaveVisible.CaretIndex = CajaClaveVisible.Text.Length;
        }
        else
        {
            CajaClave.Focus();
        }
    }

    private void RevisarMayusculas() =>
        AvisoMayusculas.Visibility = Keyboard.IsKeyToggled(Key.CapsLock) ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.CapsLock)
            RevisarMayusculas();
        base.OnPreviewKeyUp(e);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        RevisarMayusculas(); // pudo cambiar mientras se estaba en otra ventana
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        RevisarMayusculas();
        // Enter en el usuario pasa a la contraseña.
        if (e.Key == Key.Enter && CajaUsuario.IsKeyboardFocusWithin && !CajaUsuario.IsDropDownOpen)
        {
            e.Handled = true;
            EnfocarClave();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    // ───────────────────────────── Ingresar ─────────────────────────────

    private async void Ingresar_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if (string.IsNullOrWhiteSpace(CajaUsuario.Text))
        {
            MostrarError("Elija o escriba su usuario.");
            CajaUsuario.Focus();
            return;
        }
        var clave = Clave;
        if (clave.Length == 0)
        {
            MostrarError("Escriba su contraseña.");
            EnfocarClave();
            return;
        }

        _ocupado = true;
        BotonIngresar.IsEnabled = false;
        try
        {
            var sesion = await _api.IniciarSesionAsync(new IniciarSesionDto(CajaUsuario.Text.Trim(), clave, _numeroCaja));

            if (_soloAdministrador && (sesion.Usuario.Rol != Rol.Administrador || sesion.Usuario.DebeCambiarClave))
            {
                await _api.CerrarSesionAsync();
                MostrarError(sesion.Usuario.Rol != Rol.Administrador
                    ? $"{sesion.Usuario.Nombre} no es administrador."
                    : "Ese administrador tiene una contraseña temporal: debe ingresar y cambiarla primero.");
                LimpiarClave();
                return;
            }

            if (!_soloAdministrador)
                UsuariosRecientes.Recordar(CajaUsuario.Text);
            Sesion = sesion;
            ClaveEscrita = clave;
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            // Al autorizar no se está "ingresando": el título del servidor se cambia por uno que tenga sentido.
            MostrarError(_soloAdministrador && ex.Titulo is { Length: > 0 } titulo ? ex.Message.Replace(titulo, "No se pudo autorizar") : ex.Message);
            LimpiarClave();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            MostrarError("No se pudo conectar con el servidor. Revise que esté abierto en el PC principal y la red.");
        }
        finally
        {
            _ocupado = false;
            BotonIngresar.IsEnabled = true;
        }
    }

    private void LimpiarClave()
    {
        CajaClave.Clear();
        CajaClaveVisible.Clear();
        EnfocarClave();
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
    }
}
