using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Crear o modificar un usuario. Al modificar, la contraseña se deja vacía para no cambiarla,
/// o se escribe una nueva (por ejemplo, si el cajero la olvidó).
/// </summary>
public partial class VentanaEditarUsuario : Window
{
    private readonly ClienteApi _api;
    private readonly UsuarioDto? _existente;
    private bool _ocupado;

    public VentanaEditarUsuario(ClienteApi api, UsuarioDto? existente, bool esYo)
    {
        InitializeComponent();
        _api = api;
        _existente = existente;
        ListaRol.ItemsSource = new[] { new OpcionRol(Rol.Cajero), new OpcionRol(Rol.Administrador) };

        if (existente is null)
        {
            Title = TextoTitulo.Text = "Nuevo usuario";
            ListaRol.SelectedIndex = 0;
            CasillaActivo.IsChecked = true;
            CasillaActivo.Visibility = Visibility.Collapsed;
            TextoClave.Text = $"Contraseña (cajero: mínimo {Claves.MinimoCajero}, puede ser un PIN · administrador: mínimo {Claves.MinimoAdministrador}):";
        }
        else
        {
            Title = TextoTitulo.Text = "Modificar usuario";
            CajaNombre.Text = existente.Nombre;
            CajaUsuario.Text = existente.NombreUsuario;
            ListaRol.SelectedIndex = existente.Rol == Rol.Administrador ? 1 : 0;
            CasillaActivo.IsChecked = existente.Activo;
            TextoClave.Text = "Contraseña nueva (déjela vacía para no cambiarla):";

            // Uno mismo no se puede desactivar ni quitar el rol de administrador.
            if (esYo)
            {
                CasillaActivo.IsEnabled = false;
                ListaRol.IsEnabled = false;
            }
        }
    }

    public UsuarioDto? Guardado { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaNombre.Focus();
        CajaNombre.SelectAll();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Enter pasa al siguiente campo; en la confirmación de la contraseña, guarda.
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

        ErrorNombre.Text = ErrorUsuario.Text = ErrorClave.Text = ErrorGeneral.Text = "";
        var rol = (ListaRol.SelectedItem as OpcionRol)?.Rol ?? Rol.Cajero;
        var clave = CajaClave.Password.Length == 0 ? null : CajaClave.Password;
        var datos = new GuardarUsuarioDto(CajaNombre.Text.Trim(), CajaUsuario.Text.Trim(), rol,
            CasillaActivo.IsChecked == true, clave, CasillaTemporal.IsChecked == true);

        var errores = datos.Validar(esNuevo: _existente is null);
        if (!errores.ContainsKey(nameof(datos.Clave)) && clave is not null && clave != CajaConfirmar.Password)
            errores[nameof(datos.Clave)] = ["Las dos contraseñas no son iguales."];
        if (errores.Count > 0)
        {
            MostrarErrores(errores);
            return;
        }

        if (_existente is { Activo: true } && !datos.Activo &&
            MessageBox.Show(this, $"¿Desactivar a {_existente.Nombre}? Ya no podrá ingresar a la caja.", "Desactivar usuario",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            Guardado = await _api.GuardarUsuarioAsync(_existente?.Id, datos);
            DialogResult = true;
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
            ErrorGeneral.Text = "No se pudo conectar con el servidor. Intente de nuevo.";
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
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

    private sealed record OpcionRol(Rol Rol)
    {
        public override string ToString() => Rol == Rol.Administrador
            ? "Administrador (todo)"
            : "Cajero (solo vender)";
    }
}
