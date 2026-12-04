using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Proveedores;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Proveedores (solo administrador): la lista con búsqueda a la izquierda y los datos del escogido a la derecha,
/// para saber a quién llamar, cuándo pasa el vendedor y qué trae.
/// </summary>
public partial class PaginaProveedores : UserControl, IPagina
{
    private readonly ClienteApi _api;
    private readonly ConsultasPagina _consultas = new();

    private IReadOnlyList<ProveedorDto> _proveedores = [];
    private string? _ultimaBusqueda;
    private bool _ocupado;

    private ProveedorDto? _enFormulario; // null = proveedor nuevo
    private bool _llenando;
    private bool _sucio;
    private bool _cambiandoSeleccion;

    public PaginaProveedores(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) =>
        {
            NuevoProveedor(null);
            await BuscarAsync();
            if (!_consultas.Canceladas)
                CajaBusqueda.Focus();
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
            case Key.Enter when enBusqueda && CajaBusqueda.Text != _ultimaBusqueda:
                Lanzar(() => BuscarAsync());
                return true;

            case Key.Enter when enBusqueda:
                CajaNombre.Focus();
                CajaNombre.SelectAll();
                return true;

            // En las notas, Enter también guarda (son una sola línea larga).
            case Key.Enter when enFormulario:
                Lanzar(GuardarAsync);
                return true;

            case Key.Escape when _sucio:
                Deshacer();
                return true;

            case Key.F2:
                if (ConfirmarDescartar())
                    NuevoProveedor(CajaBusqueda.Text);
                return true;

            case Key.Delete when !(Keyboard.FocusedElement is TextBox caja && caja.Text.Length > 0) && !enFormulario:
                Lanzar(EliminarAsync);
                return true;

            case Key.Up or Key.Down when !enFormulario && ListaProveedores.Items.Count > 0:
                var nuevo = ListaProveedores.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                ListaProveedores.SelectedIndex = Math.Clamp(nuevo, 0, ListaProveedores.Items.Count - 1);
                ListaProveedores.ScrollIntoView(ListaProveedores.SelectedItem);
                return true;
        }
        return false;
    }

    public bool PuedeSalir() => !_ocupado && ConfirmarDescartar();

    public void AlSalir() => _consultas.Cancelar();

    public void Enfocar()
    {
        if (_consultas.Canceladas)
            return;

        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
    }

    // ───────────────────────────── Lista ─────────────────────────────

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        if (_consultas.Canceladas)
            return;

        _ultimaBusqueda = CajaBusqueda.Text;
        seleccionarId ??= _enFormulario?.Id;
        try
        {
            var proveedores = await _api.ListarProveedoresAsync(CajaBusqueda.Text, _consultas.Token);
            if (_consultas.Canceladas)
                return;

            _proveedores = proveedores;
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas)
                MostrarError("No se pudo cargar la lista: " + ex.Message);
            return;
        }

        _cambiandoSeleccion = true;
        ListaProveedores.ItemsSource = _proveedores;
        var fila = _proveedores.FirstOrDefault(p => p.Id == seleccionarId);
        ListaProveedores.SelectedItem = fila;
        _cambiandoSeleccion = false;
        if (fila is not null)
            ListaProveedores.ScrollIntoView(fila);

        TextoSubtitulo.Text = string.IsNullOrWhiteSpace(CajaBusqueda.Text)
            ? _proveedores.Count == 1 ? "1 proveedor" : $"{_proveedores.Count} proveedores"
            : $"{_proveedores.Count} encontrados";
        TextoListaVacia.Visibility = _proveedores.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoListaVacia.Text = string.IsNullOrWhiteSpace(CajaBusqueda.Text)
            ? "Todavía no hay proveedores. F2 para crear uno."
            : "No se encontró. F2 para crearlo.";
    }

    private void ListaProveedores_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cambiandoSeleccion || ListaProveedores.SelectedItem is not ProveedorDto proveedor || proveedor.Id == _enFormulario?.Id)
            return;

        if (!ConfirmarDescartar())
        {
            _cambiandoSeleccion = true;
            ListaProveedores.SelectedItem = _proveedores.FirstOrDefault(p => p.Id == _enFormulario?.Id);
            _cambiandoSeleccion = false;
            return;
        }
        Llenar(proveedor);
    }

    // ───────────────────────────── Formulario ─────────────────────────────

    private void NuevoProveedor(string? nombre)
    {
        _llenando = true;
        _enFormulario = null;
        _cambiandoSeleccion = true;
        ListaProveedores.SelectedItem = null;
        _cambiandoSeleccion = false;
        TextoTituloFormulario.Text = "NUEVO PROVEEDOR";
        CajaNombre.Text = nombre?.Trim() ?? "";
        CajaNit.Text = CajaTelefono.Text = CajaContacto.Text = CajaDias.Text = CajaNotas.Text = "";
        ErrorGeneral.Text = "";
        _llenando = false;
        _sucio = false;
        if (IsLoaded)
        {
            CajaNombre.Focus();
            CajaNombre.SelectAll();
        }
    }

    private void Llenar(ProveedorDto p)
    {
        _llenando = true;
        _enFormulario = p;
        TextoTituloFormulario.Text = "EDITAR PROVEEDOR";
        CajaNombre.Text = p.Nombre;
        CajaNit.Text = p.Nit ?? "";
        CajaTelefono.Text = p.Telefono ?? "";
        CajaContacto.Text = p.Contacto ?? "";
        CajaDias.Text = p.DiasVisita ?? "";
        CajaNotas.Text = p.Notas ?? "";
        ErrorGeneral.Text = "";
        _llenando = false;
        _sucio = false;
    }

    private void Campo_Cambio(object sender, RoutedEventArgs e)
    {
        if (!_llenando)
            _sucio = true;
    }

    private void Deshacer()
    {
        if (_enFormulario is { } proveedor)
            Llenar(proveedor);
        else
            NuevoProveedor(null);
        MostrarInfo("Se deshicieron los cambios.");
        CajaBusqueda.Focus();
    }

    private bool ConfirmarDescartar()
    {
        if (!_sucio)
            return true;
        var cual = _enFormulario is null ? "el proveedor nuevo" : $"«{_enFormulario.Nombre}»";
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

        var datos = new GuardarProveedorDto(CajaNombre.Text, CajaNit.Text, CajaTelefono.Text, CajaContacto.Text, CajaDias.Text, CajaNotas.Text);
        if (datos.Validar() is { Count: > 0 } errores)
        {
            SystemSounds.Beep.Play();
            ErrorGeneral.Text = string.Join(" ", errores.Values.SelectMany(v => v));
            return;
        }

        _ocupado = true;
        try
        {
            var nuevo = _enFormulario is null;
            var guardado = await _api.GuardarProveedorAsync(_enFormulario?.Id, datos);
            _sucio = false;
            _enFormulario = guardado;
            await BuscarAsync(guardado.Id);
            Llenar(guardado);
            MostrarInfo(nuevo ? $"Se creó el proveedor {guardado.Nombre}." : $"Se guardaron los datos de {guardado.Nombre}.");
            CajaBusqueda.Focus();
        }
        catch (ErrorApiException ex)
        {
            SystemSounds.Beep.Play();
            ErrorGeneral.Text = ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            MostrarError("No se pudo conectar con el servidor: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    private async Task EliminarAsync()
    {
        if (_enFormulario is not { } proveedor)
            return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"¿Eliminar el proveedor {proveedor.Nombre}?", "Eliminar proveedor",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        try
        {
            await _api.EliminarProveedorAsync(proveedor.Id);
            NuevoProveedor(null);
            await BuscarAsync();
            MostrarInfo($"Se eliminó {proveedor.Nombre}.");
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

    // ───────────────────────────── Botones y ayudantes ─────────────────────────────

    private void Nuevo_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ConfirmarDescartar())
            NuevoProveedor(CajaBusqueda.Text);
    }

    private void Guardar_Click(object sender, RoutedEventArgs e) => Lanzar(GuardarAsync);

    private void Eliminar_Click(object sender, RoutedEventArgs e) => Lanzar(EliminarAsync);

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
}
