using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Busca productos por nombre o código (tecla F3 en la caja).
/// Al escoger uno con Enter o doble clic, la ventana se cierra y lo devuelve en <see cref="Seleccionado"/>.
/// </summary>
public partial class VentanaProductos : Window
{
    private readonly ClienteApi _api;
    private string? _ultimaBusqueda;

    public VentanaProductos(ClienteApi api, string? textoInicial = null)
    {
        InitializeComponent();
        _api = api;
        CajaBusqueda.Text = textoInicial ?? "";
    }

    public ProductoDto? Seleccionado { get; private set; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
        await BuscarAsync();
    }

    private async Task BuscarAsync()
    {
        _ultimaBusqueda = CajaBusqueda.Text;
        TextoEstado.Text = "Buscando...";
        try
        {
            var productos = await _api.ListarProductosAsync(CajaBusqueda.Text);
            TablaProductos.ItemsSource = productos;
            if (productos.Count > 0)
                TablaProductos.SelectedIndex = 0;
            TextoEstado.Text = productos.Count == 0 ? "No se encontraron productos." : $"{productos.Count} productos";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            TextoEstado.Text = "No se pudo buscar: " + ex.Message;
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                DialogResult = false;
                break;

            // Enter en la búsqueda: busca. Si el texto no cambió desde la última búsqueda, escoge el seleccionado.
            case Key.Enter when CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text != _ultimaBusqueda:
                e.Handled = true;
                await BuscarAsync();
                break;

            case Key.Enter:
                e.Handled = true;
                Escoger();
                break;

            // Desde la caja de búsqueda, las flechas mueven la selección de la tabla.
            case Key.Down or Key.Up when CajaBusqueda.IsKeyboardFocusWithin && TablaProductos.Items.Count > 0:
                e.Handled = true;
                var nuevo = TablaProductos.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                TablaProductos.SelectedIndex = Math.Clamp(nuevo, 0, TablaProductos.Items.Count - 1);
                TablaProductos.ScrollIntoView(TablaProductos.SelectedItem);
                break;
        }
    }

    private void TablaProductos_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Escoger();

    private void Escoger()
    {
        if (TablaProductos.SelectedItem is not ProductoDto producto)
            return;
        Seleccionado = producto;
        DialogResult = true;
    }
}
