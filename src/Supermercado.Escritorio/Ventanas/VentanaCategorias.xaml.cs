using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Categorías de productos (F8 en la lista de productos): crear, renombrar y eliminar. Al eliminar una,
/// sus productos quedan sin categoría (no se borran).
/// </summary>
public partial class VentanaCategorias : Window
{
    private readonly ClienteApi _api;

    public VentanaCategorias(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
    }

    /// <summary>True si se creó, renombró o eliminó alguna (la lista de productos se actualiza).</summary>
    public bool HuboCambios { get; private set; }

    private CategoriaDto? Seleccionada => TablaCategorias.SelectedItem as CategoriaDto;

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await CargarAsync();

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            var categorias = await _api.ListarCategoriasAsync();
            TablaCategorias.ItemsSource = categorias;
            var fila = categorias.FirstOrDefault(c => c.Id == seleccionarId) ?? categorias.FirstOrDefault();
            if (fila is not null)
            {
                TablaCategorias.SelectedItem = fila;
                TablaCategorias.ScrollIntoView(fila);
            }
            MostrarInfo(categorias.Count == 0
                ? "Todavía no hay categorías. F2 para crear una (o escríbala al modificar un producto)."
                : $"{categorias.Count} categorías.");
            TablaCategorias.Focus();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar las categorías: " + ex.Message);
        }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F2:
                e.Handled = true;
                await GuardarAsync(null);
                break;
            case Key.Enter:
                e.Handled = true;
                await GuardarAsync(Seleccionada);
                break;
            case Key.Delete:
                e.Handled = true;
                await EliminarAsync();
                break;
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
        }
    }

    private async void Nueva_Click(object sender, RoutedEventArgs e) => await GuardarAsync(null);

    private async void Renombrar_Click(object sender, RoutedEventArgs e) => await GuardarAsync(Seleccionada);

    private async void Eliminar_Click(object sender, RoutedEventArgs e) => await EliminarAsync();

    private async void TablaCategorias_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await GuardarAsync(Seleccionada);

    /// <summary>Crea una categoría (actual null) o renombra la escogida.</summary>
    private async Task GuardarAsync(CategoriaDto? actual)
    {
        var titulo = actual is null ? "Nueva categoría" : "Renombrar categoría";
        var pregunta = actual is null
            ? "Nombre de la categoría (por ejemplo: Lácteos, Aseo, Bebidas):"
            : $"Nuevo nombre para «{actual.Nombre}» (sus {actual.CantidadProductos} productos la conservan):";
        var ventana = new VentanaTexto(titulo, pregunta, 1, GuardarCategoriaDto.MaximoNombre) { Owner = this };
        if (actual is not null)
        {
            ventana.CajaTexto.Text = actual.Nombre;
            ventana.CajaTexto.SelectAll();
        }
        if (ventana.ShowDialog() != true)
            return;

        try
        {
            var guardada = await _api.GuardarCategoriaAsync(actual?.Id, ventana.Texto);
            HuboCambios = true;
            await CargarAsync(guardada.Id);
            MostrarInfo(actual is null ? $"Se creó «{guardada.Nombre}»." : $"Ahora se llama «{guardada.Nombre}».");
        }
        catch (ErrorApiException ex)
        {
            MostrarError(ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            MostrarError("No se pudo guardar: " + ex.Message);
        }
    }

    private async Task EliminarAsync()
    {
        if (Seleccionada is not { } categoria)
            return;

        var aviso = categoria.CantidadProductos == 0
            ? $"¿Eliminar la categoría «{categoria.Nombre}»?"
            : $"¿Eliminar la categoría «{categoria.Nombre}»?\n\nSus {categoria.CantidadProductos} productos NO se borran: quedan sin categoría.";
        if (MessageBox.Show(this, aviso, "Eliminar categoría", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            await _api.EliminarCategoriaAsync(categoria.Id);
            HuboCambios = true;
            await CargarAsync();
            MostrarInfo($"Se eliminó «{categoria.Nombre}».");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
    }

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
