using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Pide usuario y contraseña. Se usa al abrir la caja y también para que un administrador
/// autorice algo en la caja de un cajero (por ejemplo, cambiar un precio con F8).
/// </summary>
public partial class VentanaIngreso : Window
{
    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private readonly bool _soloAdministrador;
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
            Title = "Autorización de administrador";
            TextoTitulo.Text = "Autorización de administrador";
            TextoDetalle.Text = (motivo is null ? "" : motivo + "\n") + "Un administrador debe escribir su usuario y contraseña.";
            BotonIngresar.Content = "Autorizar (Enter)";
            BotonCancelar.Content = "Cancelar (Esc)";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
        }
        else
        {
            TextoDetalle.Text = $"Caja {numeroCaja}  ·  Servidor {api.Servidor.Authority}";
        }
    }

    /// <summary>La sesión del usuario que ingresó.</summary>
    public SesionDto? Sesion { get; private set; }

    /// <summary>
    /// La contraseña escrita, para no tener que pedirla otra vez si el usuario debe cambiarla ya mismo.
    /// </summary>
    public string ClaveEscrita { get; private set; } = "";

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaUsuario.Focus();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Enter en el usuario pasa a la contraseña.
        if (e.Key == Key.Enter && CajaUsuario.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            CajaClave.Focus();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private async void Ingresar_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if (string.IsNullOrWhiteSpace(CajaUsuario.Text))
        {
            MostrarError("Escriba su usuario.");
            CajaUsuario.Focus();
            return;
        }
        if (CajaClave.Password.Length == 0)
        {
            MostrarError("Escriba su contraseña.");
            CajaClave.Focus();
            return;
        }

        _ocupado = true;
        BotonIngresar.IsEnabled = false;
        try
        {
            var sesion = await _api.IniciarSesionAsync(new IniciarSesionDto(CajaUsuario.Text.Trim(), CajaClave.Password, _numeroCaja));

            if (_soloAdministrador && (sesion.Usuario.Rol != Rol.Administrador || sesion.Usuario.DebeCambiarClave))
            {
                await _api.CerrarSesionAsync();
                MostrarError(sesion.Usuario.Rol != Rol.Administrador
                    ? $"{sesion.Usuario.Nombre} no es administrador."
                    : "Ese administrador tiene una contraseña temporal: debe ingresar y cambiarla primero.");
                LimpiarClave();
                return;
            }

            Sesion = sesion;
            ClaveEscrita = CajaClave.Password;
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            MostrarError(ex.Message);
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
        CajaClave.Focus();
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
    }
}
