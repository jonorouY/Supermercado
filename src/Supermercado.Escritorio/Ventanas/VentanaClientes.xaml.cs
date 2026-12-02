using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Clientes;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Clientes (Ctrl+L en la caja): buscar por nombre o documento y ponerlo en la venta (Enter), crear uno nuevo
/// (F2, queda puesto en la venta), modificar (F3), quitar el cliente de la venta (F4) o eliminar (Supr, solo
/// administrador y si no tiene ventas).
/// </summary>
public partial class VentanaClientes : Window
{
    private readonly ClienteApi _api;
    private readonly ClienteDto? _actual;
    private readonly int _numeroCaja;
    private readonly bool _esAdministrador;
    private string? _ultimaBusqueda;

    /// <param name="actual">El cliente que ya tiene la venta (para poder quitarlo), o null.</param>
    /// <param name="numeroCaja">Caja en la que se reciben los abonos.</param>
    /// <param name="esAdministrador">Solo un administrador cambia el cupo de crédito.</param>
    public VentanaClientes(ClienteApi api, ClienteDto? actual, int numeroCaja, bool esAdministrador)
    {
        InitializeComponent();
        _api = api;
        _actual = actual;
        _numeroCaja = numeroCaja;
        _esAdministrador = esAdministrador;
        if (actual is not null)
        {
            BotonQuitar.Visibility = Visibility.Visible;
            Title = $"Clientes — la venta es de {actual.Nombre}";
        }
    }

    /// <summary>El cliente escogido para la venta (null si no se escogió).</summary>
    public ClienteDto? Escogido { get; private set; }

    /// <summary>True si se pidió quitar el cliente de la venta.</summary>
    public bool QuitarCliente { get; private set; }

    private ClienteDto? Seleccionado => TablaClientes.SelectedItem as ClienteDto;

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
            var clientes = await _api.BuscarClientesAsync(CajaBusqueda.Text);
            TablaClientes.ItemsSource = clientes;
            var fila = clientes.FirstOrDefault(c => c.Id == seleccionarId) ?? clientes.FirstOrDefault();
            if (fila is not null)
            {
                TablaClientes.SelectedItem = fila;
                TablaClientes.ScrollIntoView(fila);
            }

            if (clientes.Count == 0)
                MostrarInfo(string.IsNullOrWhiteSpace(CajaBusqueda.Text)
                    ? "Todavía no hay clientes. F2 para crear uno."
                    : "No se encontró. F2 para crearlo con lo que escribió.");
            else
                MostrarInfo(string.IsNullOrWhiteSpace(CajaBusqueda.Text)
                    ? "Clientes más recientes. Escriba nombre o documento y presione Enter para buscar."
                    : $"{clientes.Count} encontrados. Enter: ponerlo en la venta.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo buscar: " + ex.Message);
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

            // Enter en la búsqueda con texto nuevo: busca. Si no cambió: escoge el seleccionado.
            case Key.Enter when CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text != _ultimaBusqueda:
                e.Handled = true;
                await BuscarAsync();
                break;

            case Key.Enter:
                e.Handled = true;
                Escoger();
                return;

            case Key.F2:
                e.Handled = true;
                await NuevoAsync();
                return;

            case Key.F3:
                e.Handled = true;
                await ModificarAsync();
                break;

            case Key.F4 when _actual is not null:
                e.Handled = true;
                QuitarCliente = true;
                DialogResult = true;
                return;

            case Key.F5:
                e.Handled = true;
                await AbonoAsync();
                break;

            case Key.Delete when !(CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text.Length > 0):
                e.Handled = true;
                await EliminarAsync();
                break;

            case Key.Down or Key.Up when CajaBusqueda.IsKeyboardFocusWithin && TablaClientes.Items.Count > 0:
                e.Handled = true;
                var nuevo = TablaClientes.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                TablaClientes.SelectedIndex = Math.Clamp(nuevo, 0, TablaClientes.Items.Count - 1);
                TablaClientes.ScrollIntoView(TablaClientes.SelectedItem);
                return;

            default:
                return;
        }
        CajaBusqueda.Focus();
    }

    private void Escoger()
    {
        if (Seleccionado is not { } cliente)
        {
            MostrarError("No hay ningún cliente seleccionado. Búsquelo o créelo con F2.");
            return;
        }
        Escogido = cliente;
        DialogResult = true;
    }

    /// <summary>F2: crea el cliente (con lo escrito en la búsqueda) y lo pone en la venta.</summary>
    private async Task NuevoAsync()
    {
        var ventana = new VentanaEditarCliente(_api, null, CajaBusqueda.Text, _esAdministrador) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Guardado is { } creado)
        {
            Escogido = creado;
            DialogResult = true;
            return;
        }
        await Task.CompletedTask;
        CajaBusqueda.Focus();
    }

    private async Task ModificarAsync()
    {
        if (Seleccionado is not { } cliente)
            return;
        var ventana = new VentanaEditarCliente(_api, cliente, puedeCambiarCupo: _esAdministrador) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Guardado is { } guardado)
        {
            await BuscarAsync(guardado.Id);
            MostrarInfo($"Se guardaron los datos de {guardado.Nombre}.");
        }
    }

    private async Task EliminarAsync()
    {
        if (Seleccionado is not { } cliente)
            return;
        if (MessageBox.Show(this, $"¿Eliminar el cliente {cliente.Nombre} ({cliente.Documento})?", "Eliminar cliente",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            await _api.EliminarClienteAsync(cliente.Id);
            await BuscarAsync();
            MostrarInfo($"Se eliminó {cliente.Nombre}.");
        }
        catch (ErrorApiException ex) when (ex.Estado == System.Net.HttpStatusCode.Forbidden)
        {
            MostrarError("Solo un administrador puede eliminar clientes.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
    }

    /// <summary>F5: el cliente seleccionado paga parte o todo lo que debe.</summary>
    private async Task AbonoAsync()
    {
        if (Seleccionado is not { } cliente)
        {
            MostrarError("Escoja en la lista el cliente que va a abonar.");
            return;
        }
        var ventana = new VentanaAbono(_api, cliente, _numeroCaja) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Resultado is { } estado)
        {
            await BuscarAsync(cliente.Id);
            MostrarInfo(estado.Saldo > 0
                ? $"Abono registrado. {cliente.Nombre} ahora debe {estado.Saldo:C0}."
                : $"Abono registrado. {cliente.Nombre} quedó a paz y salvo.");
        }
    }

    private void Abono_Click(object sender, RoutedEventArgs e) => _ = AbonoAsync();

    private void Nuevo_Click(object sender, RoutedEventArgs e) => _ = NuevoAsync();

    private void Modificar_Click(object sender, RoutedEventArgs e) => _ = ModificarAsync();

    private void Quitar_Click(object sender, RoutedEventArgs e)
    {
        QuitarCliente = true;
        DialogResult = true;
    }

    private void TablaClientes_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Escoger();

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
