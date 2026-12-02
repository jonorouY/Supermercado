using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Supermercado.Contratos.Clientes;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Escoger cliente (Ctrl+L en la caja, o al fiar): busca mientras se escribe por nombre, documento o teléfono y
/// lo pone en la venta (Enter). Crea uno nuevo (F2, queda puesto en la venta), modifica (F3), quita el cliente de
/// la venta (F4), registra un abono (F5) o elimina (Supr, solo administrador y si no tiene ventas).
/// A la derecha muestra cuánto debe, cuánto quedaría debiendo con esta venta y si le alcanza el cupo.
/// </summary>
public partial class VentanaClientes : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly ClienteDto? _actual;
    private readonly int _numeroCaja;
    private readonly bool _puedeCambiarCupo;
    private readonly decimal? _estaVenta;
    private readonly DispatcherTimer _esperaBusqueda = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string? _ultimaBusqueda;
    private int _consultaDetalle;

    /// <param name="actual">El cliente que ya tiene la venta (para poder quitarlo), o null.</param>
    /// <param name="numeroCaja">Caja en la que se reciben los abonos.</param>
    /// <param name="puedeCambiarCupo">Solo quien puede fiar cambia el cupo de crédito.</param>
    /// <param name="subtitulo">Por ejemplo "Para fiar la venta 1 · $ 45.000".</param>
    /// <param name="estaVenta">Lo que se va a fiar, para mostrar cuánto quedaría debiendo. Null si no se fía.</param>
    public VentanaClientes(ClienteApi api, ClienteDto? actual, int numeroCaja, bool puedeCambiarCupo,
        string? subtitulo = null, decimal? estaVenta = null)
    {
        InitializeComponent();
        _api = api;
        _actual = actual;
        _numeroCaja = numeroCaja;
        _puedeCambiarCupo = puedeCambiarCupo;
        _estaVenta = estaVenta;

        TextoSubtitulo.Text = subtitulo ?? (actual is null ? "" : $"La venta es de {actual.Nombre}");
        PanelEstaVenta.Visibility = estaVenta is null ? Visibility.Collapsed : Visibility.Visible;
        if (actual is not null)
        {
            BotonQuitar.Visibility = Visibility.Visible;
            AtajoQuitar.Text = "F4";
            AtajoQuitarTexto.Text = " quitar cliente     ";
        }

        _esperaBusqueda.Tick += async (_, _) =>
        {
            _esperaBusqueda.Stop();
            await BuscarAsync();
        };
        MostrarSeleccionado(null);
    }

    /// <summary>El cliente escogido para la venta (null si no se escogió).</summary>
    public ClienteDto? Escogido { get; private set; }

    /// <summary>True si se pidió quitar el cliente de la venta.</summary>
    public bool QuitarCliente { get; private set; }

    private ClienteDto? Seleccionado => (TablaClientes.SelectedItem as FilaCliente)?.Cliente;

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBusqueda.Focus();
        await BuscarAsync(_actual?.Id);
    }

    private void CajaBusqueda_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        _esperaBusqueda.Stop();
        _esperaBusqueda.Start();
    }

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        _esperaBusqueda.Stop();
        var buscar = CajaBusqueda.Text;
        _ultimaBusqueda = buscar;
        try
        {
            var clientes = await _api.BuscarClientesAsync(buscar);
            if (buscar != CajaBusqueda.Text)
                return; // Ya escribió otra cosa: esa búsqueda llega después.

            var filas = clientes.Select(c => new FilaCliente(c)).ToList();
            TablaClientes.ItemsSource = filas;
            var fila = filas.FirstOrDefault(f => f.Cliente.Id == seleccionarId) ?? filas.FirstOrDefault();
            TablaClientes.SelectedItem = fila;
            if (fila is not null)
                TablaClientes.ScrollIntoView(fila);

            var sinTexto = string.IsNullOrWhiteSpace(buscar);
            TextoListaVacia.Visibility = filas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TextoListaVacia.Text = sinTexto
                ? "Todavía no hay clientes.\nF2 para crear uno."
                : "No se encontró ningún cliente.\nF2 para crearlo con lo que escribió.";
            MostrarInfo(filas.Count == 0 ? ""
                : sinTexto ? $"{filas.Count} {(filas.Count == 1 ? "cliente" : "clientes")} · Al abrir muestra los más recientes"
                : $"{filas.Count} {(filas.Count == 1 ? "encontrado" : "encontrados")} · Enter: ponerlo en la venta");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo buscar: " + ex.Message);
        }
    }

    private void TablaClientes_SelectionChanged(object sender, SelectionChangedEventArgs e) => _ = MostrarSeleccionadoAsync();

    /// <summary>Llena el panel de la derecha y trae el último abono del cliente.</summary>
    private async Task MostrarSeleccionadoAsync()
    {
        var cliente = Seleccionado;
        MostrarSeleccionado(cliente);
        if (cliente is null)
            return;

        var consulta = ++_consultaDetalle;
        TextoUltimoAbono.Text = "…";
        try
        {
            var estado = await _api.EstadoCreditoAsync(cliente.Id);
            if (consulta != _consultaDetalle)
                return; // Ya escogió otro cliente.
            var abono = estado.Movimientos.FirstOrDefault(m => m.EsAbono && !m.Anulada);
            TextoUltimoAbono.Text = abono is null ? "Ninguno"
                : $"{Pesos(-abono.Valor)} · {abono.FechaHora.ToLocalTime().ToString("d MMM", Colombia)}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (consulta == _consultaDetalle)
                TextoUltimoAbono.Text = "—";
        }
    }

    private void MostrarSeleccionado(ClienteDto? cliente)
    {
        PanelSeleccionado.Opacity = cliente is null ? 0.4 : 1;
        BotonPoner.IsEnabled = cliente is not null;
        if (cliente is null)
        {
            TextoIniciales.Text = "";
            TextoNombre.Text = "Ningún cliente";
            TextoDatos.Text = "Búsquelo o créelo con F2";
            TextoDebe.Text = TextoEstaVenta.Text = TextoQuedaria.Text = TextoCupo.Text = TextoUltimoAbono.Text = "—";
            PastillaCupo.Visibility = Visibility.Collapsed;
            return;
        }

        TextoIniciales.Text = Iniciales(cliente.Nombre);
        TextoNombre.Text = cliente.Nombre;
        TextoDatos.Text = string.IsNullOrWhiteSpace(cliente.Telefono) ? cliente.Documento : $"{cliente.Documento} · {cliente.Telefono}";
        TextoDebe.Text = Pesos(cliente.Saldo);
        TextoDebe.Foreground = Recurso(cliente.Saldo > 0 ? "Rojo" : "Exito");

        var debera = cliente.Saldo + (_estaVenta ?? 0);
        TextoEstaVenta.Text = Pesos(_estaVenta ?? 0);
        TextoQuedaria.Text = Pesos(debera);
        TextoQuedaria.Foreground = Recurso(debera > 0 ? "Rojo" : "Exito");

        TextoCupo.Text = Pesos(cliente.CupoCredito);
        PastillaCupo.Visibility = Visibility.Visible;
        string pastilla;
        bool bien;
        if (cliente.CupoCredito <= 0)
            (pastilla, bien) = ("Sin cupo: pide clave", false);
        else if (_estaVenta is null)
            (pastilla, bien) = cliente.Saldo < cliente.CupoCredito
                ? ($"Le quedan {Pesos(cliente.CupoCredito - cliente.Saldo)}", true)
                : ("Cupo lleno", false);
        else
            (pastilla, bien) = debera <= cliente.CupoCredito ? ("Alcanza", true) : ("No alcanza", false);
        TextoPastillaCupo.Text = pastilla;
        TextoPastillaCupo.Foreground = Recurso(bien ? "Exito" : "Rojo");
        PastillaCupo.Background = Recurso(bien ? "ExitoSuave" : "RojoSuave");
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                return;

            // Enter con texto que aún no se buscó: busca ya. Si no cambió: escoge el seleccionado.
            case Key.Enter when CajaBusqueda.Text != _ultimaBusqueda:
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

            case Key.Down or Key.Up when TablaClientes.Items.Count > 0:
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
        var ventana = new VentanaEditarCliente(_api, null, CajaBusqueda.Text, _puedeCambiarCupo) { Owner = this };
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
        var ventana = new VentanaEditarCliente(_api, cliente, puedeCambiarCupo: _puedeCambiarCupo) { Owner = this };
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
                ? $"Abono registrado. {cliente.Nombre} ahora debe {Pesos(estado.Saldo)}."
                : $"Abono registrado. {cliente.Nombre} quedó a paz y salvo.");
        }
    }

    private void Abono_Click(object sender, RoutedEventArgs e) => _ = AbonoAsync();

    private void Nuevo_Click(object sender, RoutedEventArgs e) => _ = NuevoAsync();

    private void Modificar_Click(object sender, RoutedEventArgs e) => _ = ModificarAsync();

    private void Poner_Click(object sender, RoutedEventArgs e) => Escoger();

    private void Volver_Click(object sender, RoutedEventArgs e) => Close();

    private void Quitar_Click(object sender, RoutedEventArgs e)
    {
        QuitarCliente = true;
        DialogResult = true;
    }

    private void TablaClientes_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Escoger();

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Recurso("TextoSuave");
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        TextoEstado.Foreground = Recurso("Rojo");
        TextoEstado.Text = mensaje;
    }

    private static Brush Recurso(string nombre) => (Brush)Application.Current.FindResource(nombre);

    private static string Pesos(decimal valor) => "$ " + valor.ToString("N0", Colombia);

    private static string Iniciales(string nombre)
    {
        var partes = nombre.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return partes.Length switch
        {
            0 => "?",
            1 => partes[0][..1].ToUpper(Colombia),
            _ => (partes[0][..1] + partes[1][..1]).ToUpper(Colombia),
        };
    }

    /// <summary>Una fila de la lista de clientes.</summary>
    internal sealed record FilaCliente(ClienteDto Cliente)
    {
        public string Documento => Cliente.Documento;
        public string Nombre => Cliente.Nombre;
        public string Telefono => Cliente.Telefono ?? "";
        public string Correo => Cliente.Correo ?? "";
        public string Debe => Pesos(Cliente.Saldo);
        public Brush ColorDebe => Recurso(Cliente.Saldo > 0 ? "Rojo" : "Exito");
    }
}
