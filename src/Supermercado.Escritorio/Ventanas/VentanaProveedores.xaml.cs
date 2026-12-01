using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Proveedores;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Proveedores (F9 en la lista de productos): sus contactos para hacer pedidos. Solo administrador.</summary>
public partial class VentanaProveedores : Window
{
    private readonly ClienteApi _api;
    private string? _ultimaBusqueda;

    public VentanaProveedores(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
    }

    private ProveedorDto? Seleccionado => TablaProveedores.SelectedItem as ProveedorDto;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBusqueda.Focus();
        await BuscarAsync();
    }

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        _ultimaBusqueda = CajaBusqueda.Text;
        try
        {
            var proveedores = await _api.ListarProveedoresAsync(CajaBusqueda.Text);
            TablaProveedores.ItemsSource = proveedores;
            var fila = proveedores.FirstOrDefault(p => p.Id == seleccionarId) ?? proveedores.FirstOrDefault();
            if (fila is not null)
            {
                TablaProveedores.SelectedItem = fila;
                TablaProveedores.ScrollIntoView(fila);
            }
            MostrarDetalle();
            MostrarInfo(proveedores.Count == 0
                ? (string.IsNullOrWhiteSpace(CajaBusqueda.Text) ? "Todavía no hay proveedores. F2 para crear uno." : "No se encontró ninguno.")
                : $"{proveedores.Count} proveedores.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar la lista: " + ex.Message);
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                return;
            case Key.Enter when CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text != _ultimaBusqueda:
                e.Handled = true;
                await BuscarAsync();
                break;
            case Key.Enter:
                e.Handled = true;
                if (Seleccionado is { } seleccionado) // sin selección no hace nada (F2 crea)
                    await AbrirAsync(seleccionado);
                break;
            case Key.F2:
                e.Handled = true;
                await AbrirAsync(null);
                break;
            case Key.Delete when !(CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text.Length > 0):
                e.Handled = true;
                await EliminarAsync();
                break;
            case Key.Down or Key.Up when CajaBusqueda.IsKeyboardFocusWithin && TablaProveedores.Items.Count > 0:
                e.Handled = true;
                var nuevo = TablaProveedores.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                TablaProveedores.SelectedIndex = Math.Clamp(nuevo, 0, TablaProveedores.Items.Count - 1);
                TablaProveedores.ScrollIntoView(TablaProveedores.SelectedItem);
                return;
            default:
                return;
        }
        CajaBusqueda.Focus();
    }

    /// <summary>Abre el formulario para crear (null) o modificar.</summary>
    private async Task AbrirAsync(ProveedorDto? existente)
    {
        var ventana = new VentanaEditarProveedor(_api, existente) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Guardado is { } guardado)
        {
            await BuscarAsync(guardado.Id);
            MostrarInfo(existente is null ? $"Se creó {guardado.Nombre}." : $"Se guardaron los cambios de {guardado.Nombre}.");
        }
    }

    private async Task EliminarAsync()
    {
        if (Seleccionado is not { } proveedor)
            return;
        if (MessageBox.Show(this, $"¿Eliminar el proveedor {proveedor.Nombre}?", "Eliminar proveedor",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            await _api.EliminarProveedorAsync(proveedor.Id);
            await BuscarAsync();
            MostrarInfo($"Se eliminó {proveedor.Nombre}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
    }

    private void MostrarDetalle() =>
        TextoNotas.Text = Seleccionado is { } p
            ? (string.IsNullOrWhiteSpace(p.Notas) ? $"{p.Nombre}: sin notas." : $"{p.Nombre}: {p.Notas}")
            : "";

    private void TablaProveedores_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => MostrarDetalle();

    private async void TablaProveedores_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Seleccionado is { } p)
            await AbrirAsync(p);
    }

    private async void Nuevo_Click(object sender, RoutedEventArgs e) => await AbrirAsync(null);

    private async void Modificar_Click(object sender, RoutedEventArgs e)
    {
        if (Seleccionado is { } p)
            await AbrirAsync(p);
    }

    private async void Eliminar_Click(object sender, RoutedEventArgs e) => await EliminarAsync();

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Brushes.Black;
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        TextoEstado.Foreground = Brushes.Firebrick;
        TextoEstado.Text = mensaje;
    }
}
