using System.Globalization;
using System.Media;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Ventanas;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Clientes: la lista con búsqueda (y solo los que deben) a la izquierda; a la derecha sus datos y su cuenta de
/// fiado (lo que debe, fiados y abonos). Los cajeros crean, corrigen y reciben abonos; el cupo de crédito y
/// eliminar son solo para administradores.
/// </summary>
public partial class PaginaClientes : UserControl, IPagina
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private sealed record OpcionTipo(TipoDocumento Tipo, string Texto)
    {
        public override string ToString() => Texto; // lo que se ve en la casilla escogida
    }

    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private readonly bool _esAdministrador;
    private readonly bool _puedeCambiarCupo;
    private readonly List<OpcionTipo> _tipos;

    private IReadOnlyList<ClienteDto> _clientes = [];
    private string? _ultimaBusqueda;
    private bool _ocupado;

    // Formulario
    private ClienteDto? _enFormulario; // null = cliente nuevo
    private bool _llenando;
    private bool _sucio;
    private bool _cambiandoSeleccion;
    private bool _clientesCompactos;
    private bool _verFicha;

    public PaginaClientes(ClienteApi api, int numeroCaja, bool esAdministrador, bool puedeCambiarCupo)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaCupo);
        _api = api;
        _numeroCaja = numeroCaja;
        _esAdministrador = esAdministrador;
        _puedeCambiarCupo = puedeCambiarCupo;

        _tipos = Enum.GetValues<TipoDocumento>().Select(t => new OpcionTipo(t, $"{t.Nombre()} ({t.Sigla()})")).ToList();
        ListaTipo.ItemsSource = _tipos;
        CajaCupo.IsReadOnly = !puedeCambiarCupo;
        BotonEliminar.Visibility = esAdministrador ? Visibility.Visible : Visibility.Collapsed;
        if (!puedeCambiarCupo)
            CajaCupo.ToolTip = "Hasta cuánto se le fía sin clave de administrador. Solo un administrador lo cambia.";

        Loaded += async (_, _) =>
        {
            NuevoCliente(null);
            await BuscarAsync();
            Enfocar();
        };
    }

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        var enBusqueda = CajaBusqueda.IsKeyboardFocusWithin;
        var enFormulario = Formulario.IsKeyboardFocusWithin;
        switch (e.Key)
        {
            // Enter en la búsqueda: busca; si el texto no cambió, pasa al formulario del escogido.
            case Key.Enter when enBusqueda && CajaBusqueda.Text != _ultimaBusqueda:
                Lanzar(() => BuscarAsync());
                return true;

            case Key.Enter when enBusqueda:
                MostrarFicha(true);
                CajaNombre.Focus();
                CajaNombre.SelectAll();
                return true;

            case Key.Enter when enFormulario:
                Lanzar(GuardarAsync);
                return true;

            case Key.Escape when _sucio:
                Deshacer();
                return true;

            case Key.Escape when _clientesCompactos && _verFicha:
                MostrarFicha(false);
                CajaBusqueda.Focus();
                return true;

            case Key.F2:
                if (ConfirmarDescartar())
                    NuevoCliente(CajaBusqueda.Text);
                return true;

            case Key.F5:
                Lanzar(AbonoAsync);
                return true;

            case Key.F6:
                if (FiltroConDeuda.IsChecked == true)
                    FiltroTodos.IsChecked = true;
                else
                    FiltroConDeuda.IsChecked = true;
                return true;

            // Supr dentro de una casilla con texto borra letras; fuera de ellas elimina el cliente.
            case Key.Delete when !(Keyboard.FocusedElement is TextBox caja && caja.Text.Length > 0) && !enFormulario:
                Lanzar(EliminarAsync);
                return true;

            case Key.Up or Key.Down when !enFormulario && ListaClientes.Items.Count > 0:
                var nuevo = ListaClientes.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                ListaClientes.SelectedIndex = Math.Clamp(nuevo, 0, ListaClientes.Items.Count - 1);
                ListaClientes.ScrollIntoView(ListaClientes.SelectedItem);
                return true;
        }
        return false;
    }

    public bool PuedeSalir() => !_ocupado && ConfirmarDescartar();

    public void AlSalir()
    {
    }

    public void Enfocar()
    {
        MostrarFicha(false);
        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
    }

    // ───────────────────────────── Lista ─────────────────────────────

    private void Distribucion_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _clientesCompactos = e.NewSize.Width < 990;
        ColumnaFicha.Width = new GridLength(_clientesCompactos ? 0 : 500);
        SeparadorClientes.Width = new GridLength(_clientesCompactos ? 0 : 18);
        Grid.SetColumn(PanelFichaCliente, _clientesCompactos ? 0 : 2);
        MostrarFicha(_verFicha);
    }

    private void MostrarFicha(bool mostrar)
    {
        _verFicha = _clientesCompactos && mostrar;
        PanelListaClientes.Visibility = _verFicha ? Visibility.Collapsed : Visibility.Visible;
        PanelFichaCliente.Visibility = !_clientesCompactos || _verFicha ? Visibility.Visible : Visibility.Collapsed;
        BotonVistaCliente.Visibility = _clientesCompactos ? Visibility.Visible : Visibility.Collapsed;
        BotonVistaCliente.Content = _verFicha ? "Ver lista" : "Ver ficha";
    }

    private void VistaCliente_Click(object sender, RoutedEventArgs e)
    {
        MostrarFicha(!_verFicha);
        if (_verFicha)
            CajaNombre.Focus();
        else
            CajaBusqueda.Focus();
    }

    private void ListaClientes_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_clientesCompactos && ListaClientes.SelectedItem is FilaCliente)
            VistaCliente_Click(sender, e);
    }

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        _ultimaBusqueda = CajaBusqueda.Text;
        seleccionarId ??= _enFormulario?.Id;
        try
        {
            _clientes = await _api.BuscarClientesAsync(CajaBusqueda.Text, FiltroConDeuda.IsChecked == true);
            var deudores = FiltroConDeuda.IsChecked == true
                ? _clientes.Count
                : (await _api.BuscarClientesAsync(null, conDeuda: true)).Count;
            MostrarLista(seleccionarId, deudores);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar la lista: " + ex.Message);
        }
    }

    private void MostrarLista(int? seleccionarId, int deudores)
    {
        var filas = _clientes.Select(c => new FilaCliente(c)).ToList();
        _cambiandoSeleccion = true;
        ListaClientes.ItemsSource = filas;
        var fila = filas.FirstOrDefault(f => f.Cliente.Id == seleccionarId);
        ListaClientes.SelectedItem = fila;
        _cambiandoSeleccion = false;
        if (fila is not null)
            ListaClientes.ScrollIntoView(fila);

        TextoDeudores.Text = deudores >= 100 ? "100+" : deudores.ToString(Colombia);
        ChipDeuda.Visibility = deudores > 0 ? Visibility.Visible : Visibility.Collapsed;

        var totalDeuda = FiltroConDeuda.IsChecked == true ? $" · deben en total {_clientes.Sum(c => c.Saldo):C0}" : "";
        TextoSubtitulo.Text = (string.IsNullOrWhiteSpace(CajaBusqueda.Text)
            ? FiltroConDeuda.IsChecked == true ? $"{filas.Count} clientes deben" : "Los clientes más recientes"
            : $"{filas.Count} encontrados") + totalDeuda;

        TextoListaVacia.Visibility = filas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoListaVacia.Text = FiltroConDeuda.IsChecked == true
            ? "Ningún cliente debe."
            : string.IsNullOrWhiteSpace(CajaBusqueda.Text) ? "Todavía no hay clientes. F2 para crear uno." : "No se encontró. F2 para crearlo.";

        // Si el del formulario cambió en el servidor (por ejemplo, un abono), se actualiza su cuenta.
        if (fila is not null && !_sucio)
            Llenar(fila.Cliente);
    }

    private async void Filtro_Checked(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            await BuscarAsync();
    }

    private async void ListaClientes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cambiandoSeleccion || ListaClientes.SelectedItem is not FilaCliente fila || fila.Cliente.Id == _enFormulario?.Id)
            return;

        if (!ConfirmarDescartar())
        {
            _cambiandoSeleccion = true;
            ListaClientes.SelectedItem = ListaClientes.Items.OfType<FilaCliente>().FirstOrDefault(f => f.Cliente.Id == _enFormulario?.Id);
            _cambiandoSeleccion = false;
            return;
        }
        Llenar(fila.Cliente);
        await CargarCuentaAsync(fila.Cliente.Id);
    }

    // ───────────────────────────── Formulario ─────────────────────────────

    /// <summary>Formulario vacío para un cliente nuevo; lo escrito en la búsqueda va como documento o nombre.</summary>
    private void NuevoCliente(string? textoInicial)
    {
        _llenando = true;
        _enFormulario = null;
        _cambiandoSeleccion = true;
        ListaClientes.SelectedItem = null;
        _cambiandoSeleccion = false;

        TextoTituloFormulario.Text = "NUEVO CLIENTE";
        ListaTipo.SelectedItem = _tipos.First(t => t.Tipo == TipoDocumento.CedulaCiudadania);
        var texto = textoInicial?.Trim() ?? "";
        var limpio = GuardarClienteDto.LimpiarDocumento(texto);
        var esDocumento = limpio.Length > 0 && limpio.All(c => char.IsAsciiDigit(c) || c == '-');
        CajaNumero.Text = esDocumento ? texto : "";
        CajaNombre.Text = esDocumento ? "" : texto;
        CajaTelefono.Text = CajaCorreo.Text = CajaDireccion.Text = "";
        CajaCupo.Text = "0";
        PanelCredito.Visibility = Visibility.Collapsed;
        ErrorGeneral.Text = "";
        _llenando = false;
        _sucio = false;

        if (IsLoaded)
        {
            MostrarFicha(true);
            var primero = esDocumento ? CajaNombre : CajaNumero;
            primero.Focus();
            primero.SelectAll();
        }
    }

    private void Llenar(ClienteDto cliente)
    {
        _llenando = true;
        _enFormulario = cliente;
        TextoTituloFormulario.Text = "EDITAR CLIENTE";
        ListaTipo.SelectedItem = _tipos.First(t => t.Tipo == cliente.TipoDocumento);
        CajaNumero.Text = cliente.NumeroDocumento;
        CajaNombre.Text = cliente.Nombre;
        CajaTelefono.Text = cliente.Telefono ?? "";
        CajaCorreo.Text = cliente.Correo ?? "";
        CajaDireccion.Text = cliente.Direccion ?? "";
        CajaCupo.Text = Numeros.MostrarPrecio(cliente.CupoCredito);
        ErrorGeneral.Text = "";
        PanelCredito.Visibility = Visibility.Visible;
        MostrarSaldo(cliente.Saldo, cliente.CupoCredito);
        _llenando = false;
        _sucio = false;
    }

    private void MostrarSaldo(decimal saldo, decimal cupo)
    {
        TextoDebe.Text = saldo.ToString("C0");
        TextoDisponible.Text = saldo > cupo
            ? $"Pasó del cupo de {cupo:C0} en {saldo - cupo:C0}."
            : $"Cupo {cupo:C0} · se le puede fiar {cupo - saldo:C0} más sin clave.";
    }

    /// <summary>Trae lo que debe el cliente y sus fiados y abonos.</summary>
    private async Task CargarCuentaAsync(int clienteId)
    {
        ListaMovimientos.ItemsSource = null;
        try
        {
            var estado = await _api.EstadoCreditoAsync(clienteId);
            if (_enFormulario?.Id != clienteId)
                return; // ya escogieron otro
            MostrarSaldo(estado.Saldo, estado.Cupo);
            ListaMovimientos.ItemsSource = estado.Movimientos.Take(50).Select(m => new FilaMovimiento(m)).ToList();
            TextoSinMovimientos.Visibility = estado.Movimientos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar la cuenta del cliente: " + ex.Message);
        }
    }

    private void Campo_Cambio(object sender, RoutedEventArgs e)
    {
        if (!_llenando)
            _sucio = true;
    }

    private void Deshacer()
    {
        if (_enFormulario is { } cliente)
            Llenar(cliente);
        else
            NuevoCliente(null);
        MostrarInfo("Se deshicieron los cambios.");
        CajaBusqueda.Focus();
    }

    private bool ConfirmarDescartar()
    {
        if (!_sucio)
            return true;
        var cual = _enFormulario is null ? "el cliente nuevo" : $"«{_enFormulario.Nombre}»";
        var descartar = MessageBox.Show(Window.GetWindow(this)!, $"Hay cambios sin guardar en {cual}. ¿Descartarlos?",
            "Cambios sin guardar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (descartar)
            _sucio = false;
        return descartar;
    }

    private async Task GuardarAsync()
    {
        if (_ocupado)
            return;
        ErrorGeneral.Text = "";

        decimal? cupo = null;
        if (_puedeCambiarCupo)
        {
            if (!Numeros.IntentarLeerDinero(CajaCupo.Text.Trim().Length == 0 ? "0" : CajaCupo.Text, out var valor))
            {
                Error("Escriba el cupo en números, por ejemplo 200000 (0 si cada fiado debe pedir la clave).", CajaCupo);
                return;
            }
            cupo = valor;
        }

        var datos = new GuardarClienteDto((ListaTipo.SelectedItem as OpcionTipo)?.Tipo ?? TipoDocumento.CedulaCiudadania,
            CajaNumero.Text, CajaNombre.Text, CajaTelefono.Text, CajaCorreo.Text, CajaDireccion.Text, cupo);
        if (datos.Validar() is { Count: > 0 } errores)
        {
            Error(string.Join(" ", errores.Values.SelectMany(v => v)), null);
            return;
        }

        _ocupado = true;
        try
        {
            var nuevo = _enFormulario is null;
            var guardado = await _api.GuardarClienteAsync(_enFormulario?.Id, datos);
            _sucio = false;
            _enFormulario = guardado;
            await BuscarAsync(guardado.Id);
            Llenar(guardado);
            await CargarCuentaAsync(guardado.Id);
            MostrarInfo(nuevo ? $"Se creó el cliente {guardado.Nombre}." : $"Se guardaron los datos de {guardado.Nombre}.");
            CajaBusqueda.Focus();
        }
        catch (ErrorApiException ex)
        {
            Error(ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor: " + ex.Message, null);
        }
        finally
        {
            _ocupado = false;
        }
    }

    private async Task EliminarAsync()
    {
        if (_enFormulario is not { } cliente)
            return;
        if (!_esAdministrador)
        {
            MostrarError("Solo un administrador puede eliminar clientes.");
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this)!, $"¿Eliminar el cliente {cliente.Nombre} ({cliente.Documento})?", "Eliminar cliente",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        try
        {
            await _api.EliminarClienteAsync(cliente.Id);
            NuevoCliente(null);
            await BuscarAsync();
            MostrarInfo($"Se eliminó {cliente.Nombre}.");
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict)
        {
            MostrarError($"{cliente.Nombre} tiene ventas o abonos a su nombre y no se puede eliminar. Puede corregir sus datos.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    /// <summary>F5: el cliente del formulario paga parte o todo lo que debe.</summary>
    private async Task AbonoAsync()
    {
        if (_enFormulario is not { } cliente)
        {
            MostrarError("Escoja en la lista el cliente que va a abonar.");
            return;
        }
        var ventana = new VentanaAbono(_api, cliente, _numeroCaja) { Owner = Window.GetWindow(this) };
        if (ventana.ShowDialog() != true || ventana.Resultado is not { } estado)
            return;

        await BuscarAsync(cliente.Id);
        await CargarCuentaAsync(cliente.Id);
        var ultimo = estado.Movimientos.FirstOrDefault(m => m.EsAbono);
        MostrarInfo((ultimo is null ? "Abono registrado." : $"Abono de {-ultimo.Valor:C0} registrado.") +
                    (estado.Saldo > 0 ? $" {cliente.Nombre} ahora debe {estado.Saldo:C0}." : $" {cliente.Nombre} quedó a paz y salvo."));
    }

    // ───────────────────────────── Botones ─────────────────────────────

    private void Nuevo_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ConfirmarDescartar())
            NuevoCliente(CajaBusqueda.Text);
    }

    private void Guardar_Click(object sender, RoutedEventArgs e) => Lanzar(GuardarAsync);

    private void Eliminar_Click(object sender, RoutedEventArgs e) => Lanzar(EliminarAsync);

    private void Abono_Click(object sender, RoutedEventArgs e) => Lanzar(AbonoAsync);

    // ───────────────────────────── Ayudantes ─────────────────────────────

    /// <summary>Corre una tarea sin esperar (la tecla ya se usó) y muestra cualquier error inesperado.</summary>
    private async void Lanzar(Func<Task> tarea)
    {
        try
        {
            await tarea();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError(ex.Message);
        }
    }

    private void Error(string mensaje, Control? campo)
    {
        SystemSounds.Beep.Play();
        ErrorGeneral.Text = mensaje;
        campo?.Focus();
    }

    private void MostrarInfo(string mensaje)
    {
        BordeMensaje.Background = (Brush)FindResource("AcentoMuySuave");
        TextoMensaje.Foreground = (Brush)FindResource("AcentoTexto");
        TextoMensaje.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        BordeMensaje.Background = (Brush)FindResource("RojoSuave");
        TextoMensaje.Foreground = (Brush)FindResource("Rojo");
        TextoMensaje.Text = mensaje;
    }

    /// <summary>Una fila de la lista de clientes.</summary>
    public sealed record FilaCliente(ClienteDto Cliente)
    {
        public string Documento => Cliente.Documento;
        public string Nombre => Cliente.Nombre;
        public string Telefono => Cliente.Telefono ?? "";
        public string Saldo => Cliente.Saldo == 0 ? "—" : Cliente.Saldo.ToString("C0", Colombia);
        public string Cupo => Cliente.CupoCredito.ToString("C0", Colombia);
        public bool Debe => Cliente.Saldo > 0;
        public bool PasoCupo => Cliente.Saldo > Cliente.CupoCredito;
    }

    /// <summary>Un fiado o un abono en la cuenta del cliente.</summary>
    public sealed record FilaMovimiento(MovimientoCreditoDto Movimiento)
    {
        public bool EsAbono => Movimiento.EsAbono;
        public bool Anulada => Movimiento.Anulada;

        public string Titulo => Movimiento.EsAbono
            ? $"Abono · {Movimiento.MetodoPago?.Nombre()}"
            : $"Fiado · venta #{Movimiento.VentaId}" + (Movimiento.Anulada ? " (anulada)" : "");

        public string Detalle => $"{Movimiento.FechaHora.ToLocalTime():dd/MM/yyyy h:mm tt}" +
                                 (Movimiento.Usuario is { } u ? $" · {u}" : "") +
                                 (Movimiento.Nota is { } n ? $" · {n}" : "");

        public string Valor => (Movimiento.EsAbono ? "− " : "+ ") + Math.Abs(Movimiento.Valor).ToString("C0", Colombia);
    }
}
