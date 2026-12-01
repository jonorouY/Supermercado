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
using Supermercado.Escritorio.Impresion;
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

    private readonly ServicioImpresion _impresion;

    /// <summary>La última venta cobrada en esta caja, para reimprimir su tiquete con F5.</summary>
    private VentaDto? _ultimaVenta;

    // Último código que se pasó por el lector y no existía, con su cantidad: F8 abre el formulario
    // para crearlo y, al guardarlo, lo agrega a la venta.
    private (string Codigo, decimal Cantidad)? _noEncontrado;

    // Sesión del administrador que autorizó descuentos por encima del tope del cajero en la venta en curso.
    // Se envía al cobrar y se cierra al terminar la venta (cobrada o cancelada).
    private AutorizacionAdmin? _autorizacionDescuento;

    public MainWindow(ClienteApi api, ConfiguracionCliente configuracion, UsuarioDto usuario, TurnoDto? turno)
    {
        InitializeComponent();
        _configuracion = configuracion;
        _api = api;
        _usuario = usuario;
        _turno = turno;
        _impresion = new ServicioImpresion(api);
        Title =$"Supermercado POS - Caja {_configuracion.NumeroCaja} - {usuario.Nombre}";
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

        await AvisarStockBajoAsync();
    }

    /// <summary>Al entrar, el administrador ve cuántos productos llegaron a su mínimo (hay que pedirlos).</summary>
    private async Task AvisarStockBajoAsync()
    {
        if (!EsAdministrador || _turno is null) // sin turno ya se muestra otro aviso más importante
            return;
        try
        {
            var bajos = await _api.ListarProductosAsync(null, soloStockBajo: true);
            if (bajos.Count == 0)
                return;

            MostrarInfo($"Stock bajo: {bajos.Count} productos por pedir (F8 y luego F6 para verlos).");
            var aviso = new VentanaAvisoStockBajo(bajos) { Owner = this };
            aviso.ShowDialog();
            if (aviso.VerEnProductos)
                await GestionarProductosAsync(soloStockBajo: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // No es importante: si falla, simplemente no se avisa.
        }
        finally
        {
            CajaCodigo.Focus();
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

            case Key.F2:
                e.Handled = true;
                await VerVentasDelTurnoAsync();
                break;

            case Key.F3:
                e.Handled = true;
                await BuscarProductoAsync();
                break;

            case Key.F4:
                e.Handled = true;
                CambiarCantidad();
                break;

            case Key.F5:
                e.Handled = true;
                await ReimprimirAsync();
                break;

            case Key.F6:
                e.Handled = true;
                await AbrirOCerrarTurnoAsync();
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

            case Key.F10:
            case Key.System when e.SystemKey == Key.F10: // Windows trata F10 como tecla de sistema
                e.Handled = true;
                await ConfigurarAsync();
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

            case Key.F11:
                e.Handled = true;
                MovimientosDeCaja();
                break;

            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await DarDescuentoAsync();
                break;

            case Key.R when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await VerReportesAsync();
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
    private async Task GestionarProductosAsync(bool soloStockBajo = false)
    {
        var pendiente = _noEncontrado;
        _noEncontrado = null;

        var admin = PedirAdministrador("Administrar productos (crear, cambiar precios, desactivar).");
        if (admin is null)
            return;

        try
        {
            var ventana = new VentanaGestionProductos(admin.Api, pendiente?.Codigo, soloStockBajo) { Owner = this };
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

    /// <summary>
    /// Ejecuta una acción con la sesión de un administrador (la propia, o la de uno que autorice).
    /// Devuelve false si nadie autorizó.
    /// </summary>
    private async Task<bool> ConAdministradorAsync(string motivo, Func<ClienteApi, Task> accion)
    {
        var admin = PedirAdministrador(motivo);
        if (admin is null)
            return false;
        try
        {
            await accion(admin.Api);
            return true;
        }
        finally
        {
            await admin.TerminarAsync();
        }
    }

    /// <summary>F2: ventas del turno, para reimprimir o anular.</summary>
    private async Task VerVentasDelTurnoAsync()
    {
        if (_turno is null)
        {
            MostrarError("No hay turno abierto: no hay ventas para mostrar.");
            return;
        }

        var ventana = new VentanaVentasTurno(_api, _turno, _impresion, _turno.Cajero, ConAdministradorAsync) { Owner = this };
        ventana.ShowDialog();

        // Si se anuló la última venta, F5 debe reimprimirla con la marca de anulada.
        if (_ultimaVenta is { } ultima && ventana.Anuladas.FirstOrDefault(v => v.Id == ultima.Id) is { } anulada)
            _ultimaVenta = anulada;
        if (ventana.Anuladas.Count > 0)
            MostrarInfo(ventana.Anuladas.Count == 1
                ? $"Se anuló la venta #{ventana.Anuladas[0].Id}."
                : $"Se anularon {ventana.Anuladas.Count} ventas.");
    }

    /// <summary>Ctrl+R: reportes de ventas, ganancia, IVA y cierres. Solo administrador.</summary>
    private async Task VerReportesAsync()
    {
        var admin = PedirAdministrador("Ver los reportes de ventas.");
        if (admin is null)
            return;
        try
        {
            new VentanaReportes(admin.Api) { Owner = this }.ShowDialog();
        }
        finally
        {
            await admin.TerminarAsync();
        }
    }

    /// <summary>F11: retiros, gastos e ingresos de dinero en el turno.</summary>
    private void MovimientosDeCaja()
    {
        if (_turno is null)
        {
            MostrarError("No hay turno abierto. Presione F6 para abrir uno.");
            return;
        }
        new VentanaMovimientosCaja(_api, _turno, _impresion, ConAdministradorAsync) { Owner = this }.ShowDialog();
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

    /// <summary>Configuración (F10): datos del negocio para el tiquete e impresora de esta caja. Solo administrador.</summary>
    private async Task ConfigurarAsync()
    {
        var admin = PedirAdministrador("Configurar los datos del negocio y la impresora.");
        if (admin is null)
            return;

        try
        {
            if (new VentanaConfiguracion(admin.Api, _impresion) { Owner = this }.ShowDialog() == true)
                MostrarInfo(_impresion.Configuracion.HayImpresora
                    ? $"Configuración guardada. Impresora: {_impresion.Configuracion.NombreImpresora}."
                    : "Configuración guardada. Esta caja no tiene impresora.");
        }
        finally
        {
            await admin.TerminarAsync();
        }
    }

    /// <summary>F6: si no hay turno, lo abre; si hay, hace el cierre de caja (y luego vuelve a la ventana de ingreso).</summary>
    private async Task AbrirOCerrarTurnoAsync()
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
        if (cierre.Cerrado is not { } cerrado)
            return;

        if (_impresion.Configuracion.HayImpresora
            && MessageBox.Show(this, "¿Imprimir el cierre de caja?", "Cierre de caja", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
        {
            try
            {
                await _impresion.ImprimirCierreAsync(cerrado);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
            {
                MessageBox.Show(this, "El turno quedó cerrado, pero no se pudo imprimir: " + ex.Message +
                    "\n\nSe puede consultar después en el servidor.", "Cierre de caja", MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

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
            if (_carrito.CambiarCantidad(linea, ventana.Cantidad))
                MostrarError($"{linea.Nombre}: cantidad {linea.Cantidad:0.###}. Se quitó el descuento porque era mayor " +
                             "que lo que vale ahora; si va, déselo otra vez con Ctrl+D.");
            else
                MostrarInfo($"{linea.Nombre}: cantidad {linea.Cantidad:0.###}");
            ActualizarTotales();
        }
    }

    /// <summary>
    /// Ctrl+D: descuento al producto seleccionado, en % o en pesos. Si el cajero pasa de su tope, un administrador
    /// debe autorizar con su usuario y contraseña (una sola vez por venta).
    /// </summary>
    private async Task DarDescuentoAsync()
    {
        if (TablaCarrito.SelectedItem is not LineaCarrito linea)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger a cuál darle el descuento.");
            return;
        }

        // El tope se lee cada vez del servidor, por si el administrador lo cambió.
        decimal? tope = null;
        if (!EsAdministrador)
        {
            try
            {
                tope = (await _api.ObtenerNegocioAsync()).DescuentoMaximoCajero;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                MostrarError($"No se pudo consultar el descuento permitido ({ex.Message}). Revise la conexión con el servidor.");
                return;
            }
        }

        var ventana = new VentanaDescuento(linea, tope) { Owner = this };
        if (ventana.ShowDialog() != true)
            return;

        if (ventana.Quitar)
        {
            _carrito.PonerDescuento(linea, null);
            MostrarInfo($"Se quitó el descuento de {linea.Nombre}.");
            ActualizarTotales();
            return;
        }

        var descuento = ventana.Descuento!;
        var anterior = linea.Descuento;
        _carrito.PonerDescuento(linea, descuento);

        if (tope is { } t && linea.PorcentajeDescontado > t && _autorizacionDescuento is null)
        {
            var admin = PedirAdministrador(
                $"Autorizar descuento del {linea.PorcentajeDescontado:0.#} % a {linea.Nombre} (el tope del cajero es {t:0.##} %).");
            if (admin is null)
            {
                _carrito.PonerDescuento(linea, anterior);
                MostrarError("El descuento no se aplicó: necesita la autorización de un administrador.");
                ActualizarTotales();
                return;
            }
            _autorizacionDescuento = admin;
        }

        MostrarInfo($"{linea.Nombre}: descuento {descuento} (-{linea.DescuentoPesos:C0}). Queda en {linea.Total:C0}.");
        ActualizarTotales();
    }

    /// <summary>Cierra la sesión del administrador que autorizó descuentos (al terminar o cancelar la venta).</summary>
    private async Task TerminarAutorizacionDescuentoAsync()
    {
        if (_autorizacionDescuento is not { } admin)
            return;
        _autorizacionDescuento = null;
        try
        {
            await admin.TerminarAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Si no se pudo cerrar, la sesión vence sola.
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
        _ = TerminarAutorizacionDescuentoAsync();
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
            var venta = await _api.RegistrarVentaAsync(
                _carrito.CrearVenta(_configuracion.NumeroCaja, ventana.Pagos, _autorizacionDescuento?.Api.Token));

            _carrito.Nueva();
            await TerminarAutorizacionDescuentoAsync();
            ActualizarTotales();
            var comoPago = string.Join(" + ", venta.Pagos.Select(p => $"{p.MetodoPago} {p.Valor:C0}"));
            TextoUltimaVenta.Text = $"Venta #{venta.Id}  ·  Total {venta.Total:C0}  ·  {comoPago}";
            TextoCambio.Text = venta.Cambio.ToString("C0");
            PanelUltimaVenta.Visibility = Visibility.Visible;
            MostrarInfo(venta.Cambio > 0
                ? $"Venta #{venta.Id} guardada. Entregue el cambio: {venta.Cambio:C0}"
                : $"Venta #{venta.Id} guardada ({venta.MetodoPago.Nombre()}). No hay cambio.");
            TextoEstado.Text = "Conectado";

            _ultimaVenta = venta;
            await ImprimirDespuesDeCobrarAsync(venta);
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.PreciosCambiaron)
        {
            // Un precio cambió mientras se hacía la venta: se actualizan los precios y se avisa.
            TextoEstado.Text = "Conectado";
            await ActualizarPreciosAsync();
            MostrarError("Algunos precios cambiaron y ya se actualizaron. Revise el nuevo total con el cliente y cobre otra vez (F12).");
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.DescuentoSinAutorizacion)
        {
            // El tope bajó o la autorización venció: se pide de nuevo a un administrador.
            TextoEstado.Text = "Conectado";
            await TerminarAutorizacionDescuentoAsync();
            _cobrando = false;
            var admin = PedirAdministrador("Autorizar los descuentos de esta venta. " + ex.Message);
            if (admin is null)
            {
                MostrarError(ex.Message + " Sin autorización, quite o baje los descuentos (Ctrl+D) para poder cobrar.");
                return;
            }
            _autorizacionDescuento = admin;
            MostrarInfo("Descuentos autorizados. Presione F12 para cobrar.");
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

    // ───────────────────────────── Tiquete ─────────────────────────────

    /// <summary>
    /// Después de cobrar: abre el cajón si se pagó con efectivo e imprime el tiquete según la
    /// configuración (siempre, preguntar o nunca). Si la impresora falla, la venta ya quedó guardada.
    /// </summary>
    private async Task ImprimirDespuesDeCobrarAsync(VentaDto venta)
    {
        var config = _impresion.Configuracion;
        if (!config.HayImpresora)
            return;

        var abrirCajon = config.AbrirCajon && venta.Pagos.Any(p => p.MetodoPago == MetodoPago.Efectivo);
        try
        {
            var imprimir = config.ImprimirTiquete switch
            {
                CuandoImprimir.Siempre => true,
                CuandoImprimir.Preguntar => PreguntarImprimir(abrirCajon),
                _ => false,
            };

            if (imprimir)
                await _impresion.ImprimirVentaAsync(venta, _usuario.Nombre, abrirCajon);
            else if (abrirCajon && config.ImprimirTiquete == CuandoImprimir.Nunca)
                await _impresion.AbrirCajonAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            var cambio = venta.Cambio > 0 ? $" Entregue el cambio: {venta.Cambio:C0}." : "";
            MostrarError($"Venta #{venta.Id} guardada.{cambio} No se pudo imprimir: {ex.Message} " +
                         "Revise la impresora y presione F5 para reimprimir.");
        }
    }

    /// <summary>Modo "Preguntar": el cajón se abre antes de preguntar, para no hacer esperar al cliente.</summary>
    private bool PreguntarImprimir(bool abrirCajon)
    {
        if (abrirCajon)
            _ = _impresion.AbrirCajonAsync().ContinueWith(_ => { }, TaskScheduler.Default); // si falla, se avisa al imprimir
        return MessageBox.Show(this, "¿Imprimir el tiquete?", "Tiquete", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;
    }

    /// <summary>F5: vuelve a imprimir el tiquete de la última venta de esta caja (sin abrir el cajón).</summary>
    private async Task ReimprimirAsync()
    {
        if (_ultimaVenta is not { } venta)
        {
            MostrarError("Todavía no se ha cobrado ninguna venta en esta caja para reimprimir.");
            return;
        }
        if (!_impresion.Configuracion.HayImpresora)
        {
            MostrarError("Esta caja no tiene impresora. Un administrador la configura con F10.");
            return;
        }

        try
        {
            await _impresion.ImprimirVentaAsync(venta, _usuario.Nombre, abrirCajon: false);
            MostrarInfo($"Se reimprimió el tiquete de la venta #{venta.Id}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
        }
    }

    private async Task ActualizarPreciosAsync()
    {
        foreach (var linea in _carrito.Lineas.ToList())
        {
            try
            {
                var actual = await _api.ObtenerProductoAsync(linea.ProductoId);
                if (actual is not null && _carrito.ActualizarProducto(linea, actual))
                    MostrarError($"{linea.Nombre}: se quitó el descuento porque el precio bajó y ya era mayor que lo que vale.");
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
        var descuentos = _carrito.TotalDescuento;
        FilaDescuentos.Visibility = descuentos > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoDescuentos.Text = "-" + descuentos.ToString("C0");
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
        if (!e.Cancel)
            _ = TerminarAutorizacionDescuentoAsync();
        base.OnClosing(e);
    }

}
