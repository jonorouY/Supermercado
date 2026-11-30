using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Cambiar la contraseña propia. Sale sola al ingresar cuando el administrador le puso al usuario
/// una contraseña temporal.
/// </summary>
public partial class VentanaCambiarClave : Window
{
    private readonly ClienteApi _api;
    private readonly Rol _rol;
    private bool _ocupado;

    /// <param name="claveActual">Si se conoce (se acaba de escribir al ingresar), no se vuelve a pedir.</param>
    public VentanaCambiarClave(ClienteApi api, UsuarioDto usuario, string? claveActual)
    {
        InitializeComponent();
        _api = api;
        _rol = usuario.Rol;

        TextoDetalle.Text = (usuario.DebeCambiarClave
            ? $"{usuario.Nombre}, su contraseña es temporal. Escoja una nueva que solo usted conozca. "
            : "") + $"Mínimo {Claves.Minimo(usuario.Rol)} caracteres.";

        if (!string.IsNullOrEmpty(claveActual))
        {
            CajaActual.Password = claveActual;
            PanelActual.Visibility = Visibility.Collapsed;
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e) =>
        (PanelActual.Visibility == Visibility.Visible ? CajaActual : CajaNueva).Focus();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !CajaConfirmar.IsKeyboardFocusWithin && Keyboard.FocusedElement is UIElement actual and not Button)
        {
            e.Handled = true;
            actual.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        var error = Claves.Revisar(CajaNueva.Password, _rol);
        if (error is null && CajaNueva.Password != CajaConfirmar.Password)
            error = "Las dos contraseñas nuevas no son iguales.";
        if (error is not null)
        {
            Error(error, CajaNueva);
            return;
        }

        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            await _api.CambiarClaveAsync(new CambiarClaveDto(CajaActual.Password, CajaNueva.Password));
            MessageBox.Show(this, "La contraseña se cambió.", "Listo", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            var actualMal = ex.Errores.Keys.Any(k => k.Equals(nameof(CambiarClaveDto.ClaveActual), StringComparison.OrdinalIgnoreCase));
            if (actualMal)
                PanelActual.Visibility = Visibility.Visible;
            Error(ex.Errores.Count > 0 ? string.Join("\n", ex.Errores.Values.SelectMany(v => v)) : ex.Message,
                actualMal ? CajaActual : CajaNueva);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor. Intente de nuevo.", CajaNueva);
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
        }
    }

    private void Error(string mensaje, PasswordBox foco)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        foco.Clear();
        if (foco == CajaNueva)
            CajaConfirmar.Clear();
        foco.Focus();
    }
}
