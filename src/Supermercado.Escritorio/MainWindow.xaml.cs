using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio;

/// <summary>Ventana principal: por ahora muestra la lista de productos del servidor.</summary>
public partial class MainWindow : Window
{
    private readonly ConfiguracionCliente _configuracion;
    private readonly ClienteApi _api;

    public MainWindow()
    {
        InitializeComponent();
        _configuracion = ConfiguracionCliente.Cargar();
        _api = new ClienteApi(_configuracion);
        Title = $"Supermercado POS - Caja {_configuracion.NumeroCaja}";

        // F5 recarga la lista en cualquier momento.
        InputBindings.Add(new KeyBinding(new ComandoSimple(() => _ = CargarProductosAsync()), Key.F5, ModifierKeys.None));
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        TextoServidor.Text = $"Servidor: {_api.Servidor}";

        if (!await _api.ServidorDisponibleAsync())
        {
            TextoEstado.Text = "Sin conexión";
            MessageBox.Show(this,
                $"No se pudo conectar con el servidor en {_api.Servidor}\n\n" +
                "Revise que el programa servidor esté abierto en el PC principal y que la dirección " +
                $"en {ConfiguracionCliente.NombreArchivo} sea la correcta.",
                "Sin conexión", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var licencia = await _api.ObtenerLicenciaAsync();
            TextoLicencia.Text = licencia is null ? "Licencia: ?" : $"Licencia: {licencia.Plan}";
            TextoLicencia.ToolTip = licencia?.Mensaje;
        }
        catch (HttpRequestException)
        {
            TextoLicencia.Text = "Licencia: ?";
        }

        await CargarProductosAsync();
        CajaBusqueda.Focus();
    }

    private async Task CargarProductosAsync()
    {
        BotonActualizar.IsEnabled = false;
        TextoEstado.Text = "Cargando...";
        try
        {
            var productos = await _api.ListarProductosAsync(CajaBusqueda.Text);
            TablaProductos.ItemsSource = productos;
            TextoEstado.Text = $"{productos.Count} productos";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TextoEstado.Text = "Error de conexión";
            MessageBox.Show(this, $"No se pudieron cargar los productos:\n{ex.Message}",
                "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BotonActualizar.IsEnabled = true;
        }
    }

    private async void BotonActualizar_Click(object sender, RoutedEventArgs e) => await CargarProductosAsync();

    private async void CajaBusqueda_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            await CargarProductosAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _api.Dispose();
        base.OnClosed(e);
    }

    /// <summary>Comando mínimo para atajos de teclado.</summary>
    private sealed class ComandoSimple(Action accion) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => accion();
    }
}
