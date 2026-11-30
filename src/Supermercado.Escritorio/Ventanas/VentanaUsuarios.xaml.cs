using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Administración de usuarios (tecla F9, solo administrador): crear cajeros, cambiarles el rol,
/// ponerles una contraseña nueva si la olvidaron, o desactivarlos.
/// </summary>
public partial class VentanaUsuarios : Window
{
    private readonly ClienteApi _api;
    private readonly int _miId;
    private bool _ocupado;

    /// <param name="miId">El administrador que está usando la ventana (no puede desactivarse a sí mismo).</param>
    public VentanaUsuarios(ClienteApi api, int miId)
    {
        InitializeComponent();
        _api = api;
        _miId = miId;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await CargarAsync();

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.F2:
                e.Handled = true;
                await AbrirFormularioAsync(null);
                break;
            case Key.Enter:
                e.Handled = true;
                await AbrirFormularioAsync(Seleccionado);
                break;
        }
    }

    private async void Nuevo_Click(object sender, RoutedEventArgs e) => await AbrirFormularioAsync(null);

    private async void Modificar_Click(object sender, RoutedEventArgs e) => await AbrirFormularioAsync(Seleccionado);

    private async void TablaUsuarios_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await AbrirFormularioAsync(Seleccionado);

    private UsuarioDto? Seleccionado => (TablaUsuarios.SelectedItem as FilaUsuario)?.Usuario;

    private async Task CargarAsync(int? seleccionarId = null)
    {
        _ocupado = true;
        TextoEstado.Text = "Cargando...";
        try
        {
            var filas = (await _api.ListarUsuariosAsync()).Select(u => new FilaUsuario(u)).ToList();
            TablaUsuarios.ItemsSource = filas;
            var fila = filas.FirstOrDefault(f => f.Usuario.Id == seleccionarId) ?? filas.FirstOrDefault();
            if (fila is not null)
            {
                TablaUsuarios.SelectedItem = fila;
                TablaUsuarios.ScrollIntoView(fila);
            }
            TextoEstado.Text = $"{filas.Count} usuario(s).";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            TextoEstado.Text = "No se pudo cargar la lista: " + ex.Message;
        }
        finally
        {
            _ocupado = false;
            TablaUsuarios.Focus();
        }
    }

    private async Task AbrirFormularioAsync(UsuarioDto? existente)
    {
        var ventana = new VentanaEditarUsuario(_api, existente, esYo: existente?.Id == _miId) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Guardado is { } guardado)
            await CargarAsync(guardado.Id);
        else
            TablaUsuarios.Focus();
    }

    private sealed record FilaUsuario(UsuarioDto Usuario)
    {
        public string Nombre => Usuario.Nombre;
        public string NombreUsuario => Usuario.NombreUsuario;
        public Rol Rol => Usuario.Rol;
        public bool Activo => Usuario.Activo;
        public string Estado => !Usuario.Activo ? "Desactivado"
            : Usuario.DebeCambiarClave ? "Activo (clave temporal)"
            : "Activo";
    }
}
