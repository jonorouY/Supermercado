using System.Media;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Ventanas;

namespace Supermercado.Escritorio;

/// <summary>Cómo se cerró la pantalla de venta.</summary>
public enum ResultadoCaja
{
    /// <summary>Cerrar el programa.</summary>
    Salir,

    /// <summary>Volver a la ventana de ingreso (otro usuario, o después del cierre de caja).</summary>
    CambiarUsuario,
}

/// <summary>
/// Pantalla de venta de la caja. Todo se maneja con el teclado (y el lector de código de barras,
/// que para el computador es un teclado que escribe el código y presiona Enter).
/// </summary>
public partial class MainWindow : Window
{
    private readonly ConfiguracionCliente _configuracion;
    private readonly ClienteApi _api;
    private readonly Carrito _carrito = new();
    private readonly UsuarioDto _usuario;

    /// <summary>Turno abierto del cajero. Null si un administrador entró sin turno (no puede vender).</summary>
    private TurnoDto? _turno;

    // Si el lector pasa dos códigos muy rápido, se procesan en orden, uno por uno.
    private readonly SemaphoreSlim _enOrden = new(1, 1);

    private bool _cobrando;

    // Último código que se pasó por el lector y no existía, con su cantidad: F8 abre el formulario
    // para crearlo y, al guardarlo, lo agrega a la venta.
    private (string Codigo, decimal Cantidad)? _noEncontrado;

    public MainWindow(ClienteApi api, ConfiguracionCliente configuracion, UsuarioDto usuario, TurnoDto? turno)
    {
        InitializeComponent();
        _configuracion = configuracion;
        _api = api;
        _usuario = usuario;
        _turno = turno;
        Title = $"Supermercado POS - Caja {_configuracion.NumeroCaja} - {usuario.Nombre}";
        TextoCaja.Text = $"Caja {_configuracion.NumeroCaja}";
        TextoUsuario.Text = $"{usuario.Nombre} ({usuario.Rol})";
        TablaCarrito.ItemsSource = _carrito.Lineas;
        MostrarTurno();
    }

    /// <summary>Lo que hay que hacer después de cerrar esta ventana.</summary>
    public ResultadoCaja Resultado { get; private set; } = ResultadoCaja.Salir;

    private bool EsAdministrador => _usuario.Rol == Rol.Administrador;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        TextoServidor.Text = $"Servidor: {_api.Servidor}";
        ActualizarTotales();
        CajaCodigo.Focus();

        if (_turno is null)
            MostrarError("Entró sin turno: puede administrar productos (F8) y usuarios (F9), pero no vender. F6: abrir turno.");

        if (!await _api.ServidorDisponibleAsync())
        {
            TextoEstado.Text = "Sin conexión";
            return;
        }

        TextoEstado.Text = "Conectado";
        try
        {
            var licencia = await _api.ObtenerLicenciaAsync();
            TextoLicencia.Text = licencia is null ? "Licencia: ?" : $"Licencia: {licencia.Plan}";
            TextoLicencia.ToolTip = licencia?.Mensaje;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TextoLicencia.Text = "Licencia: ?";
        }
    }

    // ───────────────────────────── Teclado ─────────────────────────────

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_cobrando)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Enter when CajaCodigo.IsKeyboardFocusWithin:
                e.Handled = true;
                var texto = CajaCodigo.Text;
                CajaCodigo.Clear(); // se limpia ya, para que el lector pueda pasar el siguiente
                await AgregarDesdeTextoAsync(texto);
                break;

            case Key.F3:
                e.Handled = true;
                await BuscarProductoAsync();
                break;

            case Key.F4:
                e.Handled = true;
                CambiarCantidad();
                break;

            case Key.F6:
                e.Handled = true;
                AbrirOCerrarTurno();
                break;

            case Key.F7:
                e.Handled = true;
                CambiarUsuario();
                break;

            case Key.F8:
                e.Handled = true;
                await GestionarProductosAsync();
                break;

            case Key.F9:
                e.Handled = true;
                await GestionarUsuariosAsync();
                break;

            // Supr quita el producto seleccionado (si se está escribiendo un código, borra letras normalmente).
            case Key.Delete when CajaCodigo.Text.Length == 0:
                e.Handled = true;
                QuitarSeleccionado();
                break;

            case Key.Up or Key.Down:
                e.Handled = true;
                MoverSeleccion(e.Key == Key.Down ? 1 : -1);
                break;

            case Key.F12:
                e.Handled = true;
                await CobrarAsync();
                break;

            case Key.Escape:
                e.Handled = true;
                CancelarVenta();
                break;

            default:
                return;
        }

        CajaCodigo.Focus();
    }

    // ───────────────────────────── Agregar productos ─────────────────────────────

    /// <summary>Entiende "7702001000011" (1 unidad) y "3*7702001000011" o "0,5*7702001000011".</summary>
    private async Task AgregarDesdeTextoAsync(string texto)
    {
        texto = texto.Trim();
        if (texto.Length == 0)
            return;
        _noEncontrado = null;

        var cantidad = 1m;
        var codigo = texto;
        var asterisco = texto.IndexOf('*');
        if (asterisco >= 0)
        {
            if (!Numeros.IntentarLeerCantidad(texto[..asterisco], out cantidad))
            {
                MostrarError($"Cantidad no válida: '{texto[..asterisco]}'. Ejemplo: 3*7702001000011");
                return;
            }
            codigo = texto[(asterisco + 1)..].Trim();
            if (codigo.Length == 0)
            {
                MostrarError("Falta el código después del *. Ejemplo: 3*7702001000011");
                return;
            }
        }

        await _enOrden.WaitAsync();
        try
        {
            ProductoDto? producto;
            try
            {
                producto = await _api.ObtenerPorCodigoAsync(codigo);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                MostrarError($"No se pudo consultar el producto ({ex.Message}). Revise la conexión con el servidor.");
                return;
            }

            if (producto is null)
            {
                _noEncontrado = (codigo, cantidad);
                MostrarError($"No existe ningún producto con el código '{codigo}'. " +
                             "F8: crearlo ahora   ·   F3: buscarlo por nombre.");
                return;
            }

            Agregar(producto, cantidad);
        }
        finally
        {
            _enOrden.Release();
        }
    }

    private void Agregar(ProductoDto producto, decimal cantidad)
    {
        if (!producto.Activo)
        {
            MostrarError($"'{producto.Nombre}' está desactivado y no se puede vender.");
            return;
        }

        var linea = _carrito.Agregar(producto, cantidad);
        if (linea.Cantidad > RegistrarVentaDto.MaximaCantidad)
        {
            _carrito.CambiarCantidad(linea, linea.Cantidad - cantidad);
            MostrarError($"La cantidad no puede pasar de {RegistrarVentaDto.MaximaCantidad:N0}.");
            return;
        }

        Seleccionar(linea);
        MostrarInfo($"{linea.Nombre}  ×{cantidad:0.###}  {linea.PrecioUnitario:C0}");
        ActualizarTotales();
    }

    private async Task BuscarProductoAsync()
    {
        var ventana = new VentanaProductos(_api) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Seleccionado is { } producto)
        {
            // Trae el producto otra vez para tener el precio al día.
            var actual = producto;
            try { actual = await _api.ObtenerProductoAsync(producto.Id) ?? producto; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException) { }
            Agregar(actual, 1);
        }
    }

    // ───────────────────────────── Productos ─────────────────────────────

    /// <summary>
    /// Abre la administración de productos (F8). Si el último código pasado no existía,
    /// abre directo el formulario para crearlo y luego lo agrega a la venta.
    /// Un cajero necesita que un administrador autorice con su usuario y contraseña.
    /// </summary>
    private async Task GestionarProductosAsync()
    {
        var pendiente = _noEncontrado;
        _noEncontrado = null;

        var admin = PedirAdministrador("Administrar productos (crear, cambiar precios, desactivar).");
        if (admin is null)
            return;

        try
        {
            var ventana = new VentanaGestionProductos(admin.Api, pendiente?.Codigo) { Owner = this };
            ventana.ShowDialog();

            if (ventana.CreadoDesdeCaja is { } creado && pendiente is { } p)
            {
                Agregar(creado, p.Cantidad);
                return;
            }

            // Si se cambió algún precio, la venta en curso se actualiza de una vez.
            if (ventana.HuboCambios && !_carrito.EstaVacio)
            {
                await ActualizarPreciosAsync();
                MostrarInfo("Productos actualizados. Los precios de la venta en curso están al día.");
            }
        }
        finally
        {
            await admin.TerminarAsync();
        }
    }

    // ───────────────────────────── Usuarios y turno ─────────────────────────────

    /// <summary>Administrar usuarios (F9). Un cajero necesita la autorización de un administrador.</summary>
    private async Task GestionarUsuariosAsync()
    {
        var admin = PedirAdministrador("Administrar usuarios.");
        if (admin is null)
            return;

        try
        {
            new VentanaUsuarios(admin.Api, admin.UsuarioId) { Owner = this }.ShowDialog();
        }
        finally
        {
            await admin.TerminarAsync();
        }
    }

    /// <summary>
    /// Si el usuario es administrador, usa su propia sesión. Si es cajero, pide que un administrador
    /// escriba su usuario y contraseña, y usa esa sesión solo para esta tarea.
    /// </summary>
    private AutorizacionAdmin? PedirAdministrador(string motivo)
    {
        if (EsAdministrador)
            return new AutorizacionAdmin(_api, _usuario.Id, Temporal: false);

        var temporal = new ClienteApi(_configuracion);
        var ventana = new VentanaIngreso(temporal, _configuracion.NumeroCaja, soloAdministrador: true, motivo) { Owner = this };
        if (ventana.ShowDialog() != true || ventana.Sesion is null)
        {
            temporal.Dispose();
            return null;
        }
        return new AutorizacionAdmin(temporal, ventana.Sesion.Usuario.Id, Temporal: true);
    }

    /// <summary>Sesión de administrador para una tarea. Si es temporal, se cierra al terminar.</summary>
    private sealed record AutorizacionAdmin(ClienteApi Api, int UsuarioId, bool Temporal)
    {
        public async Task TerminarAsync()
        {
            if (!Temporal)
                return;
            await Api.CerrarSesionAsync();
            Api.Dispose();
        }
    }

    /// <summary>F6: si no hay turno, lo abre; si hay, hace el cierre de caja (y luego vuelve a la ventana de ingreso).</summary>
    private void AbrirOCerrarTurno()
    {
        if (_turno is null)
        {
            var abrir = new VentanaAbrirTurno(_api, _configuracion.NumeroCaja, _usuario) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            if (abrir.ShowDialog() == true && abrir.Turno is not null)
            {
                _turno = abrir.Turno;
                MostrarTurno();
                MostrarInfo("Turno abierto. Ya puede vender.");
            }
            return;
        }

        if (!_carrito.EstaVacio)
        {
            MostrarError("Hay una venta en curso. Cóbrela (F12) o cancélela (Esc) antes de cerrar el turno.");
            return;
        }

        var cierre = new VentanaCierreTurno(_api, _turno) { Owner = this };
        cierre.ShowDialog();
        if (cierre.Cerrado is null)
            return;

        _turno = null;
        Resultado = ResultadoCaja.CambiarUsuario;
        Close();
    }

    /// <summary>F7: vuelve a la ventana de ingreso. El turno sigue abierto (el mismo cajero puede seguir después).</summary>
    private void CambiarUsuario()
    {
        Resultado = ResultadoCaja.CambiarUsuario;
        Close();
        if (IsVisible)
            Resultado = ResultadoCaja.Salir; // canceló el cierre (había una venta sin cobrar)
    }

    private void MostrarTurno() =>
        TextoTurno.Text = _turno is null
            ? "Sin turno (F6 para abrir)"
            : $"Turno #{_turno.Id} desde {_turno.AbiertoEl.ToLocalTime():h:mm tt}  ·  Base {_turno.BaseInicial:C0}";

    // ───────────────────────────── Modificar carrito ─────────────────────────────

    private void CambiarCantidad()
    {
        if (TablaCarrito.SelectedItem is not LineaCarrito linea)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger uno.");
            return;
        }

        var ventana = new VentanaCantidad(linea.Nombre, linea.Cantidad) { Owner = this };
        if (ventana.ShowDialog() == true)
        {
            _carrito.CambiarCantidad(linea, ventana.Cantidad);
            MostrarInfo($"{linea.Nombre}: cantidad {linea.Cantidad:0.###}");
            ActualizarTotales();
        }
    }

    private void QuitarSeleccionado()
    {
        if (TablaCarrito.SelectedItem is not LineaCarrito linea)
            return;

        var indice = TablaCarrito.SelectedIndex;
        _carrito.Quitar(linea);
        if (_carrito.Lineas.Count > 0)
            Seleccionar(_carrito.Lineas[Math.Min(indice, _carrito.Lineas.Count - 1)]);
        MostrarInfo($"Se quitó: {linea.Nombre}");
        ActualizarTotales();
    }

    private void MoverSeleccion(int paso)
    {
        if (_carrito.EstaVacio)
            return;
        var nuevo = Math.Clamp(TablaCarrito.SelectedIndex + paso, 0, _carrito.Lineas.Count - 1);
        Seleccionar(_carrito.Lineas[nuevo]);
    }

    private void Seleccionar(LineaCarrito linea)
    {
        TablaCarrito.SelectedItem = linea;
        TablaCarrito.ScrollIntoView(linea);
    }

    private void CancelarVenta()
    {
        if (_carrito.EstaVacio)
            return;

        var respuesta = MessageBox.Show(this, "¿Cancelar la venta y vaciar el carrito?", "Cancelar venta",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (respuesta != MessageBoxResult.Yes)
            return;

        _carrito.Nueva();
        MostrarInfo("Venta cancelada.");
        ActualizarTotales();
    }

    // ───────────────────────────── Cobrar ─────────────────────────────

    private async Task CobrarAsync()
    {
        if (_carrito.EstaVacio)
        {
            MostrarError("No hay productos para cobrar.");
            return;
        }

        if (_turno is null)
        {
            MostrarError("No hay turno abierto: no se puede vender. Presione F6 para abrir un turno.");
            return;
        }

        var ventana = new VentanaCobro(_carrito.Total) { Owner = this };
        if (ventana.ShowDialog() != true)
            return;

        _cobrando = true;
        TextoEstado.Text = "Guardando venta...";
        try
        {
            var venta = await _api.RegistrarVentaAsync(_carrito.CrearVenta(_configuracion.NumeroCaja, ventana.Pagos));

            _carrito.Nueva();
            ActualizarTotales();
            var comoPago = string.Join(" + ", venta.Pagos.Select(p => $"{p.MetodoPago} {p.Valor:C0}"));
            TextoUltimaVenta.Text = $"Venta #{venta.Id}  ·  Total {venta.Total:C0}  ·  {comoPago}";
            TextoCambio.Text = venta.Cambio.ToString("C0");
            PanelUltimaVenta.Visibility = Visibility.Visible;
            MostrarInfo(venta.Cambio > 0
                ? $"Venta #{venta.Id} guardada. Entregue el cambio: {venta.Cambio:C0}"
                : $"Venta #{venta.Id} guardada ({venta.MetodoPago.Nombre()}). No hay cambio.");
            TextoEstado.Text = "Conectado";
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.PreciosCambiaron)
        {
            // Un precio cambió mientras se hacía la venta: se actualizan los precios y se avisa.
            TextoEstado.Text = "Conectado";
            await ActualizarPreciosAsync();
            MostrarError("Algunos precios cambiaron y ya se actualizaron. Revise el nuevo total con el cliente y cobre otra vez (F12).");
        }
        catch (ErrorApiException ex)
        {
            TextoEstado.Text = "Conectado";
            MostrarError("El servidor no aceptó la venta: " + ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TextoEstado.Text = "Sin conexión";
            MostrarError("No se pudo guardar la venta por un problema de conexión. Revise la red y presione F12 " +
                         "otra vez: si la venta alcanzó a guardarse, no quedará repetida.");
        }
        finally
        {
            _cobrando = false;
            CajaCodigo.Focus();
        }
    }

    private async Task ActualizarPreciosAsync()
    {
        foreach (var linea in _carrito.Lineas.ToList())
        {
            try
            {
                var actual = await _api.ObtenerProductoAsync(linea.ProductoId);
                if (actual is not null)
                    _carrito.ActualizarProducto(linea, actual);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                // Si falla uno, se deja como estaba; el servidor volverá a revisar al cobrar.
            }
        }
        ActualizarTotales();
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private void ActualizarTotales()
    {
        TextoTotal.Text = _carrito.Total.ToString("C0");
        TextoArticulos.Text = _carrito.CantidadArticulos.ToString("0.###");
        TextoSubtotal.Text = _carrito.Subtotal.ToString("C2");
        TextoIva.Text = _carrito.TotalIva.ToString("C2");
        ListaIva.ItemsSource = _carrito.DesgloseIva
            .Where(r => r.Porcentaje > 0)
            .Select(r => new { Texto = $"IVA {r.Porcentaje:0.##} % (base {r.Base:C0})", Valor = r.Iva })
            .ToList();

        // Al empezar una venta nueva se oculta el cambio de la anterior.
        if (!_carrito.EstaVacio)
            PanelUltimaVenta.Visibility = Visibility.Collapsed;
    }

    private void MostrarInfo(string mensaje)
    {
        TextoMensaje.Foreground = Brushes.Black;
        TextoMensaje.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoMensaje.Foreground = Brushes.Firebrick;
        TextoMensaje.Text = mensaje;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_carrito.EstaVacio &&
            MessageBox.Show(this, "Hay una venta sin cobrar. ¿Cerrar de todas formas?", "Cerrar caja",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

}
