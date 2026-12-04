using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// La primera vez que se abre el programa no hay usuarios: aquí se crea el primer administrador.
/// No hay ninguna contraseña "de fábrica": la escoge el dueño.
/// </summary>
public partial class VentanaAdministradorInicial : Window
{
    private readonly ClienteApi _api;
    private bool _ocupado;

    public VentanaAdministradorInicial(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
        MaxHeight = Math.Min(670, SystemParameters.WorkArea.Height - 16);
    }

    /// <summary>La sesión del administrador recién creado (queda ingresado).</summary>
    public SesionDto? Sesion { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaNombre.Focus();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_ocupado)
            e.Cancel = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Enter pasa al siguiente campo; en el último, crea.
        if (Sesion is null && e.Key == Key.Enter && !CajaConfirmar.IsKeyboardFocusWithin
            && Keyboard.FocusedElement is UIElement actual and not Button)
        {
            e.Handled = true;
            actual.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private async void Crear_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        if (Sesion is not null)
        {
            DialogResult = true;
            return;
        }

        ErrorNombre.Text = ErrorUsuario.Text = ErrorClave.Text = ErrorGeneral.Text = "";
        var datos = new CrearAdministradorInicialDto(CajaNombre.Text.Trim(), CajaUsuario.Text.Trim(), CajaClave.Password);

        var errores = datos.Validar();
        if (errores.Count == 0 && CajaClave.Password != CajaConfirmar.Password)
            errores[nameof(datos.Clave)] = ["Las dos contraseñas no son iguales."];
        if (errores.Count > 0)
        {
            MostrarErrores(errores);
            return;
        }

        _ocupado = true;
        BotonCrear.IsEnabled = false;
        try
        {
            Sesion = await _api.CrearAdministradorInicialAsync(datos);
            TituloPrimerUso.Text = "Administrador creado";
            TextoCuentaCreada.Text = $"Usuario para ingresar: {Sesion.Usuario.NombreUsuario}";
            FormularioInicial.Visibility = Visibility.Collapsed;
            PanelCuentaCreada.Visibility = Visibility.Visible;
            BotonSalir.Visibility = Visibility.Collapsed;
            BotonCrear.Content = "Continuar";
        }
        catch (ErrorApiException ex)
        {
            if (ex.Errores.Count > 0)
                MostrarErrores(ex.Errores);
            else
                ErrorGeneral.Text = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorGeneral.Text = "No se pudo conectar con el servidor. Revise que esté abierto.";
        }
        finally
        {
            _ocupado = false;
            BotonCrear.IsEnabled = true;
            if (Sesion is not null)
                BotonCrear.Focus();
        }
    }

    private void MostrarErrores(IReadOnlyDictionary<string, string[]> errores)
    {
        foreach (var (campo, mensajes) in errores)
        {
            var texto = string.Join(" ", mensajes);
            switch (campo.ToLowerInvariant())
            {
                case "nombre": ErrorNombre.Text = texto; break;
                case "nombreusuario": ErrorUsuario.Text = texto; break;
                case "clave": ErrorClave.Text = texto; break;
                default: ErrorGeneral.Text += texto + "\n"; break;
            }
        }
        System.Media.SystemSounds.Beep.Play();
    }
}
