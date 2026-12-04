using System.IO;
using System.Media;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Paginas;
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
    private UsuarioDto _usuario;
    private readonly DispatcherTimer _relojPermisos = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _relojConexion = new() { Interval = TimeSpan.FromSeconds(15) };

    // Ventas abiertas en esta caja (pestañas de arriba). _carrito es siempre el de la venta en pantalla.
    private readonly List<VentaAbierta> _ventas = [];
    private VentaAbierta _actual;
    private Carrito _carrito;

    // Cómo arma la balanza sus etiquetas (F10). Se lee del servidor al abrir la caja y al guardar la configuración.
    private FormatoBalanza _formatoBalanza = FormatoBalanza.PorDefecto;

    // False si el negocio no cobra IVA (Ajustes del programa): los productos entran a la venta sin IVA y no se muestra.
    private static bool _cobraIva => AjustesPrograma.CobraIva;

    // True cuando ya se guardaron las ventas sin cobrar y la ventana se puede cerrar sin preguntar.
    private bool _cerrarSinPreguntar;

    /// <summary>True si ya se preguntó al salir si cerrar el turno (y se escogió dejarlo abierto).</summary>
    private bool _turnoPreguntado;

    /// <summary>Si al salir se escogió hacer el cierre: a dónde ir después (cerrar el programa o volver al ingreso).</summary>
    private ResultadoCaja? _salidaDespuesDelCierre;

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

    // Sesión del administrador que autorizó descuentos o productos comunes en la venta en curso.
    private AutorizacionAdmin? _autorizacionVenta;

    public MainWindow(ClienteApi api, ConfiguracionCliente configuracion, UsuarioDto usuario, TurnoDto? turno)
    {
        InitializeComponent();
        _configuracion = configuracion;
        _api = api;
        _usuario = usuario;
        BotonComun.IsEnabled = Puede(Permiso.Descuentos);
        _turno = turno;
        _impresion = new ServicioImpresion(api);
        Title = $"Afin POS - Caja {_configuracion.NumeroCaja} - {usuario.Nombre}";
        TextoUsuario.Text = usuario.Nombre;
        TextoRol.Text = usuario.Rol == Rol.Administrador ? "Admin" : "Cajero";
        TextoInicial.Text = usuario.Nombre.Trim() is { Length: > 0 } nombre ? nombre[..1].ToUpperInvariant() : "?";
        _actual = AbrirVenta(new Carrito());
        _carrito = _actual.Carrito;
        TablaCarrito.ItemsSource = _carrito.Lineas;
        MostrarTurno();

        // Cada minuto se revisan los permisos (un administrador pudo cambiarlos en otra caja).
        _relojPermisos.Tick += async (_, _) => await RefrescarPermisosAsync();
        _relojPermisos.Start();
        Closed += (_, _) => _relojPermisos.Stop();

        // Cada 15 segundos se revisa si el servidor responde, para que "Conectado / Sin conexión" diga la verdad
        // aunque no se esté cobrando (antes solo cambiaba al abrir la caja o al cobrar).
        _relojConexion.Tick += async (_, _) => await RevisarConexionAsync();
        _relojConexion.Start();
        Closed += (_, _) => _relojConexion.Stop();

        // El punto junto a "Conectado / Sin conexión" se pone verde o rojo solo.
        System.ComponentModel.DependencyPropertyDescriptor
            .FromProperty(System.Windows.Controls.TextBlock.TextProperty, typeof(System.Windows.Controls.TextBlock))
            .AddValueChanged(TextoEstado, (_, _) =>
            {
                var color = TextoEstado.Text == "Conectado"
                    ? (Brush)FindResource("Exito")
                    : TextoEstado.Text == "Sin conexión" ? (Brush)FindResource("Rojo") : (Brush)FindResource("TextoSuave");
                PuntoConexion.Fill = color;
                PuntoAvatar.Fill = color;
                TextoEstado.Foreground = color;
            });
    }

    private bool _revisandoConexion;

    private async Task RevisarConexionAsync()
    {
        // Mientras se guarda una venta (u otro aviso) no se toca: lo maneja el cobro.
        if (_revisandoConexion || TextoEstado.Text is not ("Conectado" or "Sin conexión"))
            return;
        _revisandoConexion = true;
        try
        {
            var disponible = await _api.ServidorDisponibleAsync();
            if (TextoEstado.Text is "Conectado" or "Sin conexión")
                TextoEstado.Text = disponible ? "Conectado" : "Sin conexión";
        }
        finally
        {
            _revisandoConexion = false;
        }
    }

    /// <summary>Lo que hay que hacer después de cerrar esta ventana.</summary>
    public ResultadoCaja Resultado { get; private set; } = ResultadoCaja.Salir;

    /// <summary>
    /// Vuelve a leer del servidor los permisos del usuario: si un administrador se los cambió mientras está en la caja,
    /// la caja se entera sin tener que volver a ingresar. Sin conexión deja los que tenía (el servidor revisa igual).
    /// </summary>
    private async Task RefrescarPermisosAsync()
    {
        try
        {
            var alDia = await _api.UsuarioActualAsync();
            if (alDia.Id == _usuario.Id)
            {
                _usuario = alDia;
                BotonComun.IsEnabled = Puede(Permiso.Descuentos);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
        }
    }

    private bool EsAdministrador => _usuario.Rol == Rol.Administrador;

    /// <summary>True si es administrador o es un cajero al que se le dio ese permiso (en Usuarios).</summary>
    private bool Puede(Permiso permiso) => _usuario.Puede(permiso);

    // ───────────────────────────── Menú lateral en pantallas pequeñas ─────────────────────────────

    /// <summary>Qué tan apretado va el menú: normal, compacto (más pequeño) o solo íconos (el nombre sale al pasar el mouse).</summary>
    private int _nivelMenu = -1;

    /// <summary>
    /// En portátiles el menú completo (unos 1.000 px de alto) no cabe. Se prueba de mayor a menor tamaño y se deja
    /// el primero que cabe sin desplazarse; si ni con solo íconos cabe, queda la barra para desplazarlo.
    /// </summary>
    private void AjustarMenu()
    {
        for (var nivel = 0; nivel <= 2; nivel++)
        {
            AplicarNivelMenu(nivel);
            DesplazarMenu.UpdateLayout();
            if (DesplazarMenu.ExtentHeight <= DesplazarMenu.ViewportHeight + 0.5)
                return;
        }
    }

    private void AplicarNivelMenu(int nivel)
    {
        if (nivel == _nivelMenu)
            return;
        _nivelMenu = nivel;
        var normal = nivel == 0;
        var soloIconos = nivel == 2;

        LogoMenu.Width = LogoMenu.Height = normal ? 58 : 40;
        LogoMenu.Margin = new Thickness(0, 0, 0, normal ? 26 : 10);
        SeparadorMenu.Margin = new Thickness(10, normal ? 14 : 5, 10, normal ? 14 : 5);
        foreach (var boton in PanelMenu.Children.OfType<System.Windows.Controls.Button>())
        {
            boton.Padding = new Thickness(4, normal ? 10 : soloIconos ? 8 : 6, 4, normal ? 10 : soloIconos ? 8 : 6);
            boton.Margin = new Thickness(0, normal ? 3 : 1, 0, normal ? 3 : 1);
            if (boton.Content is not System.Windows.Controls.StackPanel { Children.Count: 2 } contenido
                || contenido.Children[0] is not System.Windows.Controls.TextBlock icono || contenido.Children[1] is not System.Windows.Controls.TextBlock nombre)
                continue;
            icono.FontSize = normal ? 22 : 19;
            nombre.FontSize = normal ? 12 : 11;
            nombre.Margin = new Thickness(0, normal ? 5 : 3, 0, 0);
            nombre.Visibility = soloIconos ? Visibility.Collapsed : Visibility.Visible;
        }
        AvatarMenu.Width = AvatarMenu.Height = normal ? 48 : 36;
        TextoRol.Visibility = normal ? Visibility.Visible : Visibility.Collapsed;
        TextoUsuario.Visibility = soloIconos ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// La pantalla de venta en portátiles: el recibo y la búsqueda por nombre se angostan para que el código de barras
    /// tenga espacio, y con poca altura el botón Cobrar se achica para que el TOTAL siempre se vea.
    /// </summary>
    private void PaginaVender_SizeChanged(object sender, SizeChangedEventArgs e) => AjustarVender();

    private void AjustarVender()
    {
        var ancho = PaginaVender.ActualWidth;
        var compacta = ActualHeight < 660 || ancho < 980;
        var muyBaja = ActualHeight < 525;
        var dosFilas = ancho < 670 && !muyBaja;
        ColumnaBuscarNombre.Width = new GridLength(ancho >= 1450 ? 340 : ancho >= 1100 ? 250 : compacta ? 170 : 210);
        CabeceraVentas.Margin = new Thickness(0, 0, 0, compacta ? 6 : 13);
        FilaBusqueda.Height = compacta ? 42 : 60;
        TarjetasAcciones.Columns = dosFilas ? 3 : 6;
        TarjetasAcciones.Margin = new Thickness(-4, compacta ? 5 : 10, -4, 0);
        foreach (var boton in TarjetasAcciones.Children.OfType<System.Windows.Controls.Button>())
        {
            boton.Margin = new Thickness(4, 0, 4, dosFilas ? 3 : 0);
            boton.Padding = compacta ? new Thickness(4, 6, 4, 6) : new Thickness(20, 18, 20, 18);
            // En una fila compacta se prioriza el nombre. El tooltip conserva la descripción y el atajo.
            if (boton.Content is System.Windows.Controls.DockPanel panel)
            {
                panel.Children[0].Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
                panel.Children[1].Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
                if (panel.Children[2] is System.Windows.Controls.StackPanel textos)
                    textos.Children[1].Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        PanelCarrito.Margin = compacta ? new Thickness(0, 4, 0, 4) : new Thickness(0, 10, 0, 10);
        AtajosCarrito.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        CabeceraCarrito.Margin = muyBaja ? new Thickness(10, 3, 10, 2) : new Thickness(13, 10, 13, 8);
        ColumnasCarrito.Padding = muyBaja ? new Thickness(13, 0, 13, 2) : new Thickness(13, 0, 13, 7);
        EstadoCaja.Margin = new Thickness(0, muyBaja ? 2 : 7, 0, 0);
        AtajosPieCaja.Visibility = muyBaja ? Visibility.Collapsed : Visibility.Visible;
        TextoMensaje.TextWrapping = compacta ? TextWrapping.NoWrap : TextWrapping.Wrap;
        ImportesVenta.Tag = muyBaja;
        TextoIvaTarifas.TextWrapping = muyBaja ? TextWrapping.NoWrap : TextWrapping.Wrap;
        TextoIvaTarifas.MaxWidth = muyBaja ? 92 : 245;
        BotonCobrar.MinHeight = compacta ? 48 : ActualHeight < 780 ? 57 : 76;
        var franjaEstrecha = ancho < 1340;
        Grid.SetColumnSpan(ImportesVenta, franjaEstrecha ? 2 : 1);
        Grid.SetRow(AccionesTotales, franjaEstrecha ? 1 : 0);
        AccionesTotales.Margin = franjaEstrecha ? new Thickness(0, compacta ? 2 : 5, 0, 0) : new Thickness(6, 0, 0, 0);
    }
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var entroConTurno = _turno is not null;
        AjustarVender();
        AjustarMenu();
        SizeChanged += (_, cambio) =>
        {
            if (cambio.HeightChanged)
                AjustarMenu();
        };
        TextoServidor.Text = _api.Servidor.ToString().Replace("http://", "").Replace("https://", "").TrimEnd('/');
        ActualizarTotales();
        CajaCodigo.Focus();

        if (_turno is null)
            MostrarError("Entró sin turno: puede administrar productos (F8) y usuarios (Ctrl+U), pero no vender. F6: abrir turno.");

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

        await LeerNegocioAsync();
        await RestaurarVentasAsync();
        if (entroConTurno)
            await AvisarStockBajoAsync();
    }

    /// <summary>Lee de la configuración del negocio cómo arma la balanza sus etiquetas y si se cobra IVA.</summary>
    private async Task LeerNegocioAsync()
    {
        try
        {
            var negocio = await _api.ObtenerNegocioAsync();
            _formatoBalanza = negocio.FormatoBalanza;
            AjustesPrograma.CobraIva = negocio.CobraIva;
            ActualizarTotales();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Se queda el formato común.
        }
    }

    /// <summary>Al entrar o abrir un turno, avisa al administrador de los productos que llegaron a su mínimo.</summary>
    private async Task AvisarStockBajoAsync()
    {
        if (!EsAdministrador || _turno is null) // sin turno ya se muestra otro aviso más importante
            return;
        var clave = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{_api.Servidor}|{_configuracion.NumeroCaja}|{_usuario.Id}")));
        var carpetaAvisos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Supermercado", "AvisosStock");
        var marca = Path.Combine(carpetaAvisos, clave);
        try
        {
            if (File.GetLastWriteTime(marca).Date == DateTime.Today)
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Si no se puede leer la preferencia, se muestra el aviso.
        }
        try
        {
            var bajos = await _api.ListarProductosAsync(null, soloStockBajo: true, detallePedido: true);
            if (bajos.Count == 0)
                return;

            MostrarInfo($"Stock bajo: {bajos.Count} productos por pedir (F8 y luego F6 para verlos).");
            var aviso = new VentanaAvisoStockBajo(bajos, _impresion) { Owner = this };
            aviso.ShowDialog();
            if (aviso.OmitirPorHoy)
            {
                try
                {
                    Directory.CreateDirectory(carpetaAvisos);
                    File.WriteAllText(marca, "");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MostrarError("No se pudo guardar la preferencia del aviso de stock.");
                }
            }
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

        // En otra página (Productos, Usuarios...), ella recibe primero la tecla. De las teclas de la caja solo
        // siguen funcionando las que llevan a otra parte; Esc vuelve a la venta. Lo demás (letras, números,
        // flechas en las casillas) llega normal a la página.
        if (_pagina is { } pagina)
        {
            if (pagina.ManejarTecla(e))
            {
                e.Handled = true;
                return;
            }

            var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            var navega = e.Key is Key.Escape or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11
                         || (e.Key == Key.System && e.SystemKey == Key.F10)
                         || (ctrl && e.Key is Key.U or Key.R or Key.K or Key.P);
            if (!navega)
                return;

            e.Handled = true;
            switch (e.Key)
            {
                case Key.Escape: await SalirDePaginaAsync(); break;
                case Key.F6: await AbrirOCerrarTurnoAsync(); break;
                case Key.F7: await CambiarUsuarioAsync(); break;
                case Key.F8: await GestionarProductosAsync(); break;
                case Key.F9: await MovimientosDeCajaAsync(); break;
                case Key.F10 or Key.System: await ConfigurarAsync(); break;
                case Key.F11: await VerVentasDelTurnoAsync(); break;
                case Key.U: await GestionarUsuariosAsync(); break;
                case Key.R: await VerReportesAsync(); break;
                case Key.K: await GestionarClientesAsync(); break;
                case Key.P: await GestionarProveedoresAsync(); break;
            }
            EnfocarPantalla();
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

            case Key.F1:
                e.Handled = true;
                await NuevaVentaAsync();
                break;

            case Key.Tab when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                e.Handled = true;
                await SiguienteVentaAsync();
                break;

            // Ctrl+1 ... Ctrl+9 (teclas de arriba o del teclado numérico): ir directo a esa venta.
            case >= Key.D1 and <= Key.D9 when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await IrAVentaAsync(e.Key - Key.D0);
                break;

            case >= Key.NumPad1 and <= Key.NumPad9 when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await IrAVentaAsync(e.Key - Key.NumPad0);
                break;

            // Teclas como en el diseño de Afin POS: F2 buscar, F3 cantidad, F4 descuento.
            case Key.F2:
                e.Handled = true;
                await BuscarProductoAsync();
                break;

            case Key.F3:
                e.Handled = true;
                CambiarCantidad();
                break;

            case Key.F4:
                e.Handled = true;
                await DarDescuentoAsync();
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
                await CambiarUsuarioAsync();
                break;

            case Key.F8:
                e.Handled = true;
                await GestionarProductosAsync();
                break;

            case Key.F9:
                e.Handled = true;
                await MovimientosDeCajaAsync();
                break;

            case Key.U when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await GestionarUsuariosAsync();
                break;

            case Key.F10:
            case Key.System when e.SystemKey == Key.F10: // Windows trata F10 como tecla de sistema
                e.Handled = true;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                    await ConfigurarAsync();
                else
                    AgregarGranel();
                break;

            case Key.Insert:
                e.Handled = true;
                AgregarComun();
                break;

            // Supr quita el producto seleccionado (si se está escribiendo un código, borra letras normalmente).
            case Key.Delete when CajaCodigo.Text.Length == 0:
                e.Handled = true;
                QuitarSeleccionado();
                break;

            case Key.Add or Key.Subtract when CajaCodigo.Text.Length == 0 && !_carrito.EstaVacio:
            case Key.OemPlus or Key.OemMinus when !CajaCodigo.IsKeyboardFocusWithin && !_carrito.EstaVacio:
                e.Handled = true;
                SumarCantidad(e.Key is Key.Add or Key.OemPlus ? 1 : -1);
                break;

            case Key.Up or Key.Down:
                e.Handled = true;
                MoverSeleccion(e.Key == Key.Down ? 1 : -1);
                break;

            case Key.F11:
                e.Handled = true;
                await VerVentasDelTurnoAsync();
                break;

            case Key.D when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await DarDescuentoAsync();
                break;

            case Key.L when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                ElegirCliente();
                break;

            case Key.R when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await VerReportesAsync();
                break;

            case Key.K when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await GestionarClientesAsync();
                break;

            case Key.P when Keyboard.Modifiers == ModifierKeys.Control:
                e.Handled = true;
                await GestionarProveedoresAsync();
                break;

            case Key.F12:
                e.Handled = true;
                await CobrarAsync();
                break;

            case Key.Escape:
                e.Handled = true;
                await CancelarVentaAsync();
                break;

            default:
                return;
        }

        EnfocarPantalla();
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

        // La venta donde se pasó el código: si el cajero cambia de venta mientras se consulta el servidor,
        // el producto no debe caer en la otra.
        var ventaDelCodigo = _actual;

        await _enOrden.WaitAsync();
        try
        {
            ProductoDto? producto;
            LecturaBalanza? balanza = null;
            try
            {
                producto = await _api.ObtenerPorCodigoAsync(codigo);

                // Si no es el código de un producto, puede ser una etiqueta de la balanza (producto + peso).
                if (producto is null)
                {
                    balanza = CodigoBalanza.Interpretar(codigo, _formatoBalanza, out var errorBalanza);
                    if (errorBalanza is not null)
                    {
                        MostrarError(errorBalanza);
                        return;
                    }
                    if (balanza is not null)
                        producto = await _api.ObtenerPorCodigoBalanzaAsync(balanza.CodigoProducto);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                MostrarError($"No se pudo consultar el producto ({ex.Message}). Revise la conexión con el servidor.");
                return;
            }

            if (_actual != ventaDelCodigo)
            {
                MostrarError($"Se cambió de venta mientras se buscaba '{codigo}': no se agregó. Páselo otra vez en la venta correcta.");
                return;
            }

            if (balanza is not null)
            {
                if (producto is null)
                {
                    MostrarError($"Etiqueta de báscula: no se encontró un producto para el código {balanza.CodigoProducto}. " +
                                 "Revisa su código de barras y la opción Granel en Productos (F8).");
                    return;
                }
                // "2*etiqueta" = dos paquetes iguales.
                Agregar(producto, Math.Round(balanza.Peso * cantidad, 3));
                return;
            }

            if (producto is null)
            {
                _noEncontrado = (codigo, cantidad);
                MostrarError($"No existe ningún producto con el código '{codigo}'. " +
                             "F8: crearlo ahora   ·   F2: buscarlo por nombre.");
                return;
            }

            if (asterisco < 0 && producto is { Activo: true, PrecioVenta: > 0 } && EsGranel(producto))
                AgregarGranel(producto);
            else
                Agregar(producto, cantidad);
        }
        finally
        {
            _enOrden.Release();
        }
    }

    // ───────────────────────────── Varias ventas a la vez (pestañas) ─────────────────────────────

    /// <summary>
    /// Una venta abierta en esta caja (una pestaña). Mientras no es la que está en pantalla, queda guardada
    /// en el servidor: si la caja se cierra o se cae, vuelve a aparecer al abrirla.
    /// </summary>
    private sealed class VentaAbierta(int numero, Carrito carrito)
    {
        public int Numero { get; } = numero;
        public Carrito Carrito { get; } = carrito;

        /// <summary>Id de la copia guardada en el servidor (null si no tiene).</summary>
        public long? RespaldoId { get; set; }

        public string Nombre => $"Venta {Numero}";
    }

    /// <summary>Lo que muestra cada botón de venta (arriba).</summary>
    private sealed record PestanaVenta(VentaAbierta Venta, string Texto, bool EsActual, string Ayuda);

    /// <summary>
    /// Agrega una venta con el número libre más bajo (si se cerró la Venta 1 y queda la Venta 2, la nueva vuelve
    /// a ser la Venta 1) y la deja en orden entre los botones de arriba.
    /// </summary>
    private VentaAbierta AbrirVenta(Carrito carrito)
    {
        var numero = 1;
        while (_ventas.Any(v => v.Numero == numero))
            numero++;

        var venta = new VentaAbierta(numero, carrito);
        var posicion = _ventas.FindIndex(v => v.Numero > numero);
        _ventas.Insert(posicion < 0 ? _ventas.Count : posicion, venta);
        return venta;
    }

    /// <summary>F1: abre otra venta (para atender a otro cliente) sin perder la que está en pantalla.</summary>
    private async Task NuevaVentaAsync()
    {
        if (_carrito.EstaVacio)
        {
            MostrarInfo($"{_actual.Nombre} está vacía: úsela para el nuevo cliente.");
            return;
        }

        var nueva = AbrirVenta(new Carrito());
        var anterior = _actual;
        await CambiarAAsync(nueva);
        MostrarInfo($"{nueva.Nombre} abierta. {anterior.Nombre} quedó guardada arriba: Ctrl+Tab o clic para volver a ella.");
    }

    /// <summary>Ctrl+1, Ctrl+2...: va directo a esa venta (la primera, la segunda... de las pestañas).</summary>
    private async Task IrAVentaAsync(int posicion)
    {
        if (posicion < 1 || posicion > _ventas.Count)
        {
            MostrarError(_ventas.Count == 1
                ? "Solo hay una venta abierta. F1: abrir otra."
                : $"Hay {_ventas.Count} ventas abiertas: use Ctrl+1 a Ctrl+{_ventas.Count}.");
            return;
        }
        var destino = _ventas[posicion - 1];
        await CambiarAAsync(destino);
        MostrarInfo($"{destino.Nombre}: {_carrito.Total:C0}.");
    }

    /// <summary>Ctrl+Tab: pasa a la siguiente venta abierta.</summary>
    private async Task SiguienteVentaAsync()
    {
        if (_ventas.Count < 2)
        {
            MostrarInfo("Solo hay una venta abierta. F1: abrir otra para atender a otro cliente.");
            return;
        }
        var siguiente = _ventas[(_ventas.IndexOf(_actual) + 1) % _ventas.Count];
        await CambiarAAsync(siguiente);
        MostrarInfo($"{siguiente.Nombre}: {_carrito.Total:C0}.");
    }

    /// <summary>Clic en el botón de una venta (arriba): pasa a esa venta.</summary>
    private async void BotonVenta_Click(object sender, RoutedEventArgs e)
    {
        if (_cobrando || (sender as FrameworkElement)?.Tag is not PestanaVenta pestana)
            return;
        if (pestana.Venta != _actual)
        {
            await CambiarAAsync(pestana.Venta);
            MostrarInfo($"{pestana.Venta.Nombre}: {_carrito.Total:C0}.");
        }
        CajaCodigo.Focus();
    }

    /// <summary>Botón "+ Nueva venta" (igual que F1).</summary>
    private async void NuevaVenta_Click(object sender, RoutedEventArgs e)
    {
        if (_cobrando)
            return;
        await NuevaVentaAsync();
        CajaCodigo.Focus();
    }

    /// <summary>
    /// Pone en pantalla otra venta. La que se deja se guarda en el servidor (o se cierra si estaba vacía)
    /// y la que se toma deja de estar guardada allá (ahora está en pantalla).
    /// </summary>
    private async Task CambiarAAsync(VentaAbierta destino)
    {
        if (destino == _actual)
            return;

        // La venta que se deja sigue en su pestaña (aunque esté vacía) para volver a ella cuando se quiera;
        // solo se guarda copia en el servidor si tiene productos. Las pestañas se cierran con Esc.
        var anterior = _actual;
        if (anterior.Carrito.EstaVacio)
            await BorrarRespaldoAsync(anterior);
        else
            await GuardarRespaldoAsync(anterior);
        await TerminarAutorizacionVentaAsync(); // la autorización era para la venta que se dejó

        _actual = destino;
        _carrito = destino.Carrito;
        _noEncontrado = null;
        await BorrarRespaldoAsync(destino);

        TablaCarrito.ItemsSource = _carrito.Lineas;
        if (_carrito.Lineas.LastOrDefault() is { } ultima)
            Seleccionar(ultima);
        ActualizarTotales();
    }

    /// <summary>Guarda (o reemplaza) la copia de la venta en el servidor. Devuelve false si no se pudo.</summary>
    private async Task<bool> GuardarRespaldoAsync(VentaAbierta venta)
    {
        try
        {
            var datos = new GuardarVentaEnEsperaDto(_configuracion.NumeroCaja, venta.Nombre,
                venta.Carrito.Lineas.Select(l => l.ParaVenta()).ToList(),
                venta.Carrito.Cliente?.Id,
                venta == _actual && venta.Carrito.Lineas.Any(l => l.Comun is not null) ? _autorizacionVenta?.Api.Token : null);
            VentaEnEsperaDto respaldo;
            try
            {
                respaldo = await _api.PonerEnEsperaAsync(datos);
            }
            catch (ErrorApiException ex) when (EsFaltaAutorizacionComun(ex))
            {
                await RefrescarPermisosAsync();
                var admin = PedirAdministrador($"Autorizar los productos comunes para guardar {venta.Nombre} en espera.");
                if (admin is null)
                {
                    MostrarError($"No se guardó {venta.Nombre} en espera. {ex.Message}");
                    return false;
                }
                try
                {
                    respaldo = await _api.PonerEnEsperaAsync(datos with { TokenAutorizacion = admin.Api.Token });
                }
                finally
                {
                    await admin.TerminarAsync();
                }
            }
            await BorrarRespaldoAsync(venta);
            venta.RespaldoId = respaldo.Id;
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError($"No se pudo guardar una copia de {venta.Nombre} en el servidor ({ex.Message}). " +
                         "Sigue abierta arriba, pero si se cierra la caja se perdería.");
            return false;
        }
    }

    /// <summary>Borra la copia del servidor (si tiene). Si falla, se deja anotada y se borra la próxima vez.</summary>
    private async Task BorrarRespaldoAsync(VentaAbierta venta)
    {
        if (venta.RespaldoId is not { } id)
            return;
        try
        {
            await _api.QuitarDeEsperaAsync(id); // false = ya no estaba: igual sirve
            venta.RespaldoId = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Se intenta de nuevo al volver a guardarla o tomarla.
        }
    }

    /// <summary>
    /// Al abrir la caja, vuelve a abrir las ventas que quedaron sin cobrar en ella (por ejemplo, si se cerró el
    /// programa con varias ventas abiertas), con los precios de hoy.
    /// </summary>
    private async Task RestaurarVentasAsync()
    {
        IReadOnlyList<VentaEnEsperaDto> guardadas;
        try
        {
            guardadas = await _api.VentasEnEsperaAsync(_configuracion.NumeroCaja);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            return;
        }
        if (guardadas.Count == 0)
            return;

        // Si la venta en pantalla está vacía, las guardadas toman su lugar (Venta 1, Venta 2...).
        if (_carrito.EstaVacio && _ventas.Count == 1)
        {
            _ventas.Clear();
        }

        var omitidos = new List<string>();
        var primera = (VentaAbierta?)null;
        foreach (var guardada in guardadas)
        {
            var carrito = new Carrito();
            foreach (var linea in guardada.Lineas)
            {
                if (linea.Comun is { } comun)
                {
                    var lineaComun = carrito.AgregarComun(comun, linea.Cantidad, _cobraIva);
                    if (linea.Descuento is not null)
                        carrito.PonerDescuento(lineaComun, linea.Descuento);
                    continue;
                }
                ProductoDto? producto = null;
                try { producto = await _api.ObtenerProductoAsync(linea.ProductoId); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException) { }
                // Igual que al pasar un código: desactivados y productos sin precio ($0) no entran.
                if (producto is not { Activo: true } || producto.PrecioVenta <= 0)
                {
                    omitidos.Add(linea.Nombre);
                    continue;
                }
                var enCarrito = carrito.Agregar(ParaVender(producto), linea.Cantidad);
                if (linea.Descuento is not null)
                    carrito.PonerDescuento(enCarrito, linea.Descuento);
            }

            if (carrito.EstaVacio)
            {
                // Ningún producto se pudo recuperar: se borra la copia (si falla la red, se intenta la próxima vez).
                try { await _api.QuitarDeEsperaAsync(guardada.Id); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException) { }
                continue;
            }

            // El cliente que tenía la venta (si todavía existe).
            if (guardada.ClienteId is { } clienteId)
            {
                try { carrito.Cliente = await _api.ObtenerClienteAsync(clienteId); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException) { }
            }

            var venta = AbrirVenta(carrito);
            venta.RespaldoId = guardada.Id;
            primera ??= venta;
        }

        if (_ventas.Count == 0) // ninguna se pudo recuperar
        {
            var vacia = AbrirVenta(new Carrito());
            primera = vacia;
        }
        if (!_ventas.Contains(_actual) && primera is not null)
        {
            _actual = primera;
            _carrito = primera.Carrito;
            await BorrarRespaldoAsync(primera);
            TablaCarrito.ItemsSource = _carrito.Lineas;
        }
        ActualizarTotales();

        var abiertas = _ventas.Count(v => !v.Carrito.EstaVacio);
        var texto = $"Se recuperaron {abiertas} venta(s) sin cobrar de esta caja (arriba; Ctrl+Tab para cambiar).";
        if (omitidos.Count > 0)
            MostrarError(texto + " No se agregaron (ya no existen, están desactivados o no tienen precio): " + string.Join(", ", omitidos) + ".");
        else
            MostrarInfo(texto);
    }

    /// <summary>Los botones de arriba, uno por venta abierta; la que está en pantalla va resaltada.</summary>
    private void ActualizarPestanas() =>
        BarraVentas.ItemsSource = _ventas
            .Select((v, i) => new PestanaVenta(
                v,
                v.Carrito.EstaVacio ? $"{v.Nombre} (vacía)" : $"{v.Nombre}  ·  {v.Carrito.Total:C0}",
                v == _actual,
                i < 9 ? $"Clic o Ctrl+{i + 1} para ir a esta venta" : "Clic para ir a esta venta"))
            .ToList();

    private void Agregar(ProductoDto producto, decimal cantidad)
    {
        if (!producto.Activo)
        {
            MostrarError($"'{producto.Nombre}' está desactivado y no se puede vender.");
            return;
        }
        if (producto.PrecioVenta <= 0)
        {
            MostrarError($"'{producto.Nombre}' no tiene precio ($0). Un administrador debe ponérselo en F8 antes de venderlo.");
            return;
        }

        if (cantidad <= 0 || (_carrito.Lineas.FirstOrDefault(l => l.ProductoId == producto.Id)?.Cantidad ?? 0) + cantidad >
            RegistrarVentaDto.MaximaCantidad)
        {
            MostrarError($"La cantidad debe ser mayor que cero y no pasar de {RegistrarVentaDto.MaximaCantidad:N0}.");
            return;
        }

        RegistrarEnCarrito(_carrito.Agregar(ParaVender(producto), cantidad), cantidad);
    }

    private void RegistrarEnCarrito(LineaCarrito linea, decimal cantidad)
    {
        // Al pasar el primer producto de la siguiente venta se oculta el cambio de la anterior
        // (no antes: si al cobrar se pasó a otra venta abierta, el cajero aún debe ver el cambio).
        PanelUltimaVenta.Visibility = Visibility.Collapsed;
        Seleccionar(linea);
        MostrarInfo($"{linea.Nombre} · {cantidad:0.###}{(linea.EsGranel ? " kg" : "")} · {linea.TextoPrecio}");
        ActualizarTotales();
    }

    private static bool EsGranel(ProductoDto producto) => producto.EsGranel || producto.CodigoBalanza is not null;

    private void AgregarGranel(ProductoDto? producto = null)
    {
        var ventana = new VentanaGranel(_api, _formatoBalanza, _actual.Nombre, producto) { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Seleccionado is { } seleccionado)
            Agregar(seleccionado, ventana.Peso);
    }

    private readonly List<ProductoComunDto> _comunesRecientes = [];

    private void AgregarComun()
    {
        if (!Puede(Permiso.Descuentos))
        {
            MostrarError("Su usuario no tiene permiso para vender productos comunes. Pida a un administrador que lo active.");
            return;
        }

        var ventana = new VentanaProductoComun(_cobraIva, _comunesRecientes) { Owner = this };
        if (ventana.ShowDialog() != true || ventana.Producto is not { } comun)
            return;
        _comunesRecientes.RemoveAll(p => p.Nombre == comun.Nombre && p.Precio == comun.Precio && p.PorcentajeIva == comun.PorcentajeIva);
        _comunesRecientes.Insert(0, comun);
        if (_comunesRecientes.Count > 4)
            _comunesRecientes.RemoveAt(4);
        RegistrarEnCarrito(_carrito.AgregarComun(comun, ventana.Unidades, _cobraIva), ventana.Unidades);
    }

    private async Task BuscarProductoAsync()
    {
        var ventana = new VentanaProductos(_api, $"{_actual.Nombre} · Caja {_configuracion.NumeroCaja}") { Owner = this };
        if (ventana.ShowDialog() == true && ventana.Seleccionado is { } producto)
        {
            // Trae el producto otra vez para tener el precio al día.
            var actual = producto;
            try { actual = await _api.ObtenerProductoAsync(producto.Id) ?? producto; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException) { }
            Agregar(actual, ventana.Cantidad);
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
        if (_pagina is PaginaProductos && pendiente is null && !soloStockBajo)
            return; // ya está en Productos

        var admin = PedirAdministrador("Administrar productos (crear, cambiar precios, desactivar).", Permiso.Productos);
        if (admin is null)
            return;

        var pagina = new PaginaProductos(admin.Api, pendiente?.Codigo, soloStockBajo);
        pagina.ProveedoresPedidos += () => Ejecutar(GestionarProveedoresAsync);
        if (pendiente is { } p)
        {
            // Se creó el producto que no existía: vuelve a la venta y lo agrega.
            pagina.CreadoDesdeCaja += async creado =>
            {
                if (!await SalirDePaginaAsync())
                    return;
                if (creado.PrecioVenta > 0 && EsGranel(creado))
                    AgregarGranel(creado);
                else
                    Agregar(creado, p.Cantidad);
            };
        }
        await MostrarPaginaAsync(pagina, MenuProductos, admin);
    }

    // ───────────────────────────── Páginas ─────────────────────────────

    // La página que se está viendo en lugar de la venta (null = la venta) y, si un administrador autorizó
    // a un cajero para entrar, la sesión de ese administrador (se cierra al salir de la página).
    private IPagina? _pagina;
    private AutorizacionAdmin? _adminPagina;

    /// <summary>Muestra una página (Productos, Usuarios...) en lugar de la venta. La venta queda intacta.</summary>
    private async Task MostrarPaginaAsync(IPagina pagina, System.Windows.Controls.Button menu, AutorizacionAdmin? admin)
    {
        if (!await SalirDePaginaAsync())
        {
            if (admin is not null)
                await admin.TerminarAsync();
            return;
        }

        _pagina = pagina;
        _adminPagina = admin;
        ContenedorPagina.Content = pagina;
        PaginaVender.Visibility = Visibility.Collapsed;
        PanelPagina.Visibility = Visibility.Visible;
        MarcarMenu(menu);
        await Dispatcher.InvokeAsync(pagina.Enfocar, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Vuelve a la pantalla de venta. Devuelve false si la página tiene cambios y la persona se queda.</summary>
    private async Task<bool> SalirDePaginaAsync()
    {
        if (_pagina is not { } pagina)
            return true;
        if (!pagina.PuedeSalir())
            return false;

        pagina.AlSalir();
        _pagina = null;
        ContenedorPagina.Content = null;
        PanelPagina.Visibility = Visibility.Collapsed;
        PaginaVender.Visibility = Visibility.Visible;
        MarcarMenu(MenuVender);

        var admin = _adminPagina;
        _adminPagina = null;
        if (admin is not null)
            await admin.TerminarAsync();

        // Si se cambió algún precio, la venta en curso se actualiza de una vez.
        if (pagina is PaginaProductos { HuboCambios: true } && !_carrito.EstaVacio)
        {
            await ActualizarPreciosAsync();
            MostrarInfo("Productos actualizados. Los precios de la venta en curso están al día.");
        }
        CajaCodigo.Focus();
        return true;
    }

    /// <summary>Pone en naranja el botón del menú lateral de la sección que se está viendo.</summary>
    private void MarcarMenu(System.Windows.Controls.Button activo)
    {
        foreach (var boton in new[] { MenuVender, MenuVentasTurno, MenuMovimientos, MenuCierre, MenuProductos, MenuClientes, MenuProveedores, MenuReportes, MenuUsuarios, MenuAjustes })
            boton.Tag = boton == activo ? "Activo" : null;
    }

    /// <summary>Lleva el cursor a donde se trabaja: la página abierta o el buscador de la venta.</summary>
    private void EnfocarPantalla()
    {
        if (_pagina is { } pagina)
            pagina.Enfocar();
        else
            CajaCodigo.Focus();
    }

    private void Vender_Click(object sender, RoutedEventArgs e) => Ejecutar(async () => { await SalirDePaginaAsync(); });

    // ───────────────────────────── Usuarios y turno ─────────────────────────────

    /// <summary>Usuarios (Ctrl+U). Un cajero necesita la autorización de un administrador.</summary>
    private async Task GestionarUsuariosAsync()
    {
        if (_pagina is PaginaUsuarios)
            return;
        var admin = PedirAdministrador("Administrar usuarios.");
        if (admin is null)
            return;
        await MostrarPaginaAsync(new PaginaUsuarios(admin.Api, admin.UsuarioId), MenuUsuarios, admin);
    }

    /// <summary>
    /// Si el usuario es administrador, usa su propia sesión. Si es cajero, pide que un administrador
    /// escriba su usuario y contraseña, y usa esa sesión solo para esta tarea.
    /// </summary>
    private AutorizacionAdmin? PedirAdministrador(string motivo, Permiso? permiso = null)
    {
        // Un cajero con el permiso de esta tarea no necesita la clave de un administrador.
        if (EsAdministrador || (permiso is { } p && Puede(p)))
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
    private async Task<bool> ConAdministradorAsync(string motivo, Func<ClienteApi, Task> accion, Permiso? permiso = null)
    {
        var admin = PedirAdministrador(motivo, permiso);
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

    /// <summary>F11: ventas del turno, para reimprimir o anular.</summary>
    private async Task VerVentasDelTurnoAsync()
    {
        if (_turno is null)
        {
            if (_pagina is not null)
                await SalirDePaginaAsync(); // el aviso sale en la pantalla de venta
            MostrarError("No hay turno abierto: no hay ventas para mostrar.");
            return;
        }
        if (_pagina is PaginaVentasTurno)
            return;

        var pagina = new PaginaVentasTurno(_api, _turno, _impresion, (motivo, accion) => ConAdministradorAsync(motivo, accion, Permiso.AnularVentas));
        // Si se anula la última venta, F5 debe reimprimirla con la marca de anulada.
        pagina.VentaAnulada += anulada =>
        {
            if (_ultimaVenta?.Id == anulada.Id)
                _ultimaVenta = anulada;
        };
        await MostrarPaginaAsync(pagina, MenuVentasTurno, admin: null);
    }

    /// <summary>
    /// Ctrl+K: clientes y su cuenta de fiado. Cualquier cajero los crea, corrige y recibe abonos; el cupo y eliminar son
    /// solo para administradores.
    /// </summary>
    private async Task GestionarClientesAsync()
    {
        if (_pagina is PaginaClientes)
            return;
        await MostrarPaginaAsync(new PaginaClientes(_api, _configuracion.NumeroCaja, EsAdministrador, Puede(Permiso.Fiar)), MenuClientes, null);
    }

    /// <summary>Ctrl+P: proveedores (a quién se le pide y cuándo pasa el vendedor). Solo administrador.</summary>
    private async Task GestionarProveedoresAsync()
    {
        if (_pagina is PaginaProveedores)
            return;
        var admin = PedirAdministrador("Administrar los proveedores.", Permiso.Proveedores);
        if (admin is null)
            return;
        await MostrarPaginaAsync(new PaginaProveedores(admin.Api), MenuProveedores, admin);
    }

    /// <summary>Ctrl+R: reportes de ventas, ganancia, IVA y cierres. Solo administrador.</summary>
    private async Task VerReportesAsync()
    {
        if (_pagina is PaginaReportes)
            return;
        var admin = PedirAdministrador("Ver los reportes de ventas.", Permiso.Reportes);
        if (admin is null)
            return;
        await MostrarPaginaAsync(new PaginaReportes(admin.Api), MenuReportes, admin);
    }

    /// <summary>F9: retiros, gastos e ingresos de dinero en el turno.</summary>
    private async Task MovimientosDeCajaAsync()
    {
        if (_turno is null)
        {
            if (_pagina is not null)
                await SalirDePaginaAsync(); // el aviso sale en la pantalla de venta
            MostrarError("No hay turno abierto. Presione F6 para abrir uno.");
            return;
        }
        if (_pagina is PaginaMovimientos)
            return;
        await MostrarPaginaAsync(new PaginaMovimientos(_api, _turno, _impresion, Puede(Permiso.DineroCaja),
            (motivo, accion) => ConAdministradorAsync(motivo, accion, Permiso.DineroCaja)),
            MenuMovimientos, admin: null);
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

    /// <summary>Ajustes (F10): datos del negocio, balanza, impresora de esta caja y copias. Solo administrador.</summary>
    private async Task ConfigurarAsync()
    {
        if (_pagina is PaginaAjustes)
            return;
        var admin = PedirAdministrador("Configurar los datos del negocio, la impresora y las copias.");
        if (admin is null)
            return;

        var pagina = new PaginaAjustes(admin.Api, _impresion, _configuracion.NumeroCaja, _usuario.Nombre);
        pagina.LicenciaActualizada += licencia =>
        {
            TextoLicencia.Text = $"Licencia: {licencia.Plan}";
            TextoLicencia.ToolTip = licencia.Mensaje;
        };
        pagina.Guardado += () => Ejecutar(async () =>
        {
            if (!await SalirDePaginaAsync())
                return;
            await LeerNegocioAsync(); // por si cambió el formato de la balanza o el IVA
            MostrarInfo(_impresion.Configuracion.HayImpresora
                ? $"Ajustes guardados. Impresora: {_impresion.Configuracion.NombreImpresora}."
                : "Ajustes guardados. Esta caja no tiene impresora.");
        });
        pagina.Cancelado += () => Ejecutar(async () => { await SalirDePaginaAsync(); });
        await MostrarPaginaAsync(pagina, MenuAjustes, admin);
    }

    /// <summary>F6: si no hay turno, lo abre; si hay, hace el cierre de caja (y luego vuelve a la ventana de ingreso).</summary>
    private async Task AbrirOCerrarTurnoAsync()
    {
        if (_pagina is PaginaCierre)
            return;
        // El turno se maneja desde la pantalla de venta (ahí se ven las ventas sin cobrar).
        if (!await SalirDePaginaAsync())
            return;

        if (_turno is null)
        {
            var abrir = new VentanaAbrirTurno(_api, _configuracion.NumeroCaja, _usuario) { Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            if (abrir.ShowDialog() == true && abrir.Turno is not null)
            {
                _turno = abrir.Turno;
                MostrarTurno();
                MostrarInfo("Turno abierto. Ya puede vender.");
                await AvisarStockBajoAsync();
            }
            return;
        }

        // Todas las ventas abiertas (pestañas) deben cobrarse o cancelarse antes del cierre.
        var sinCobrar = _ventas.Where(v => !v.Carrito.EstaVacio).ToList();
        if (sinCobrar.Count > 0)
        {
            var cuales = string.Join(", ", sinCobrar.Select(v => v.Nombre));
            MessageBox.Show(this,
                $"Hay {sinCobrar.Count} venta(s) sin cobrar: {cuales}.\n\n" +
                "Cóbrelas (F12) o cancélelas (Esc) antes de cerrar el turno. Use Ctrl+Tab para pasar de una a otra.",
                "Ventas sin cobrar", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (_carrito.EstaVacio)
                await SiguienteVentaAsync();
            return;
        }

        // El cierre se hace en su propia página (contar el efectivo y luego ver el resultado).
        var cierre = new PaginaCierre(_api, _impresion, _turno);
        cierre.Volver += () => Ejecutar(async () =>
        {
            _salidaDespuesDelCierre = null; // no se cerró: si luego se cierra con F6, vuelve al ingreso como siempre
            await SalirDePaginaAsync();
        });
        cierre.Terminado += _ => Ejecutar(async () =>
        {
            await SalirDePaginaAsync();
            _turno = null;
            Resultado = _salidaDespuesDelCierre ?? ResultadoCaja.CambiarUsuario;
            Close();
        });
        await MostrarPaginaAsync(cierre, MenuCierre, null);
    }


    /// <summary>F7: vuelve a la ventana de ingreso. Si hay turno abierto, OnClosing ofrece hacer el cierre (o dejarlo abierto).</summary>
    private async Task CambiarUsuarioAsync()
    {
        if (!await SalirDePaginaAsync())
            return;
        // Si hay ventas sin cobrar, OnClosing pregunta y las guarda antes de cerrar (o vuelve a Salir si se cancela).
        Resultado = ResultadoCaja.CambiarUsuario;
        Close();
    }

    private void MostrarTurno()
    {
        TextoTurno.Text = _turno is null
            ? $"· Caja {_configuracion.NumeroCaja} · Sin turno abierto"
            : $"· Caja {_configuracion.NumeroCaja} · Turno #{_turno.Id} desde {_turno.AbiertoEl.ToLocalTime():h:mm tt} · Base {_turno.BaseInicial:C0}";
        TextoBotonTurno.Text = _turno is null ? "Abrir turno" : "Cierre de caja";
    }

    // ───────────────────────────── Botones de la pantalla ─────────────────────────────
    // Cada botón hace lo mismo que su tecla (que sigue funcionando). Después, el cursor vuelve al buscador
    // para que el lector de código pueda seguir pasando productos.

    private async void Ejecutar(Func<Task> accion)
    {
        if (_cobrando)
            return;
        await accion();
        EnfocarPantalla();
    }

    private void Ejecutar(Action accion) => Ejecutar(() => { accion(); return Task.CompletedTask; });

    private void Cobrar_Click(object sender, RoutedEventArgs e) => Ejecutar(CobrarAsync);
    private void Cancelar_Click(object sender, RoutedEventArgs e) => Ejecutar(CancelarVentaAsync);
    private void Reimprimir_Click(object sender, RoutedEventArgs e) => Ejecutar(ReimprimirAsync);
    private void Buscar_Click(object sender, RoutedEventArgs e) => Ejecutar(BuscarProductoAsync);
    private void Cantidad_Click(object sender, RoutedEventArgs e) => Ejecutar(CambiarCantidad);
    private void Descuento_Click(object sender, RoutedEventArgs e) => Ejecutar(DarDescuentoAsync);
    private void Quitar_Click(object sender, RoutedEventArgs e) => Ejecutar(QuitarSeleccionado);
    private void Granel_Click(object sender, RoutedEventArgs e) => Ejecutar(() => AgregarGranel());
    private void Comun_Click(object sender, RoutedEventArgs e) => Ejecutar(AgregarComun);
    private void VentasTurno_Click(object sender, RoutedEventArgs e) => Ejecutar(VerVentasDelTurnoAsync);
    private void Movimientos_Click(object sender, RoutedEventArgs e) => Ejecutar(MovimientosDeCajaAsync);
    private void Turno_Click(object sender, RoutedEventArgs e) => Ejecutar(AbrirOCerrarTurnoAsync);
    private void Productos_Click(object sender, RoutedEventArgs e) => Ejecutar(() => GestionarProductosAsync());
    private void Clientes_Click(object sender, RoutedEventArgs e) => Ejecutar(GestionarClientesAsync);
    private void Proveedores_Click(object sender, RoutedEventArgs e) => Ejecutar(GestionarProveedoresAsync);
    private void Reportes_Click(object sender, RoutedEventArgs e) => Ejecutar(VerReportesAsync);
    private void Usuarios_Click(object sender, RoutedEventArgs e) => Ejecutar(GestionarUsuariosAsync);
    private void Configuracion_Click(object sender, RoutedEventArgs e) => Ejecutar(ConfigurarAsync);
    private void CambiarUsuario_Click(object sender, RoutedEventArgs e) => Ejecutar(CambiarUsuarioAsync);

    private void Mas_Click(object sender, RoutedEventArgs e) =>
        Ejecutar(() => SumarCantidad(1, (sender as FrameworkElement)?.DataContext as LineaCarrito));
    private void Menos_Click(object sender, RoutedEventArgs e) =>
        Ejecutar(() => SumarCantidad(-1, (sender as FrameworkElement)?.DataContext as LineaCarrito));

    /// <summary>Botones − y +: una unidad más o menos del producto destacado (nunca baja de 1; para quitarlo, Quitar).</summary>
    private void SumarCantidad(int unidades, LineaCarrito? fila = null)
    {
        if ((fila ?? TablaCarrito.SelectedItem as LineaCarrito ?? _carrito.Lineas.LastOrDefault()) is not { } linea)
            return;

        var nueva = linea.Cantidad + (linea.EsGranel ? unidades * 0.25m : unidades);
        if (nueva <= 0)
        {
            MostrarInfo("Para sacar el producto de la venta use Quitar (Supr).");
            return;
        }
        if (nueva > RegistrarVentaDto.MaximaCantidad)
        {
            MostrarError($"La cantidad no puede pasar de {RegistrarVentaDto.MaximaCantidad:N0}.");
            return;
        }

        if (_carrito.CambiarCantidad(linea, nueva))
            MostrarError($"{linea.Nombre}: se quitó el descuento porque era mayor que lo que vale ahora.");
        else
            MostrarInfo($"{linea.Nombre}: cantidad {linea.Cantidad:0.###}");
        Seleccionar(linea);
        ActualizarTotales();
    }

    /// <summary>
    /// Tocar un producto de la lista lo selecciona. WPF solo selecciona una fila si puede tomar el foco, y las filas
    /// no lo toman (el cursor debe quedarse en el buscador para el lector), así que se selecciona a mano.
    /// </summary>
    private void TablaCarrito_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject tocado
            && TablaCarrito.ContainerFromElement(tocado) is System.Windows.Controls.ListBoxItem { DataContext: LineaCarrito linea })
        {
            Seleccionar(linea);
        }
    }

    /// <summary>Al tocar un producto de la lista, el cursor vuelve al buscador (para seguir pasando productos).</summary>
    private void TablaCarrito_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        Dispatcher.BeginInvoke(() => CajaCodigo.Focus());

    // ───────────────────────────── Modificar carrito ─────────────────────────────

    private void CambiarCantidad()
    {
        if (TablaCarrito.SelectedItem is not LineaCarrito linea)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger uno.");
            return;
        }

        var numero = _carrito.Lineas.IndexOf(linea) + 1;
        var otras = linea.Comun is not null ? 0 : _carrito.Lineas.Where(l => !ReferenceEquals(l, linea) && l.ProductoId == linea.ProductoId).Sum(l => l.Cantidad);
        var ventana = new VentanaCantidad(linea, $"{_actual.Nombre} · línea {numero}", otras) { Owner = this };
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
        if (!Puede(Permiso.Descuentos))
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

        var ventana = new VentanaDescuento(linea, tope, $"{_actual.Nombre} · línea {_carrito.Lineas.IndexOf(linea) + 1}") { Owner = this };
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

        if (tope is { } t && linea.PorcentajeDescontado > t && _autorizacionVenta is null)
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
            _autorizacionVenta = admin;
        }

        MostrarInfo($"{linea.Nombre}: descuento {descuento} (-{linea.DescuentoPesos:C0}). Queda en {linea.Total:C0}.");
        ActualizarTotales();
    }

    /// <summary>
    /// Ctrl+L: buscar o crear un cliente y ponerlo en la venta en pantalla (sale en el tiquete). También sirve
    /// para quitarlo.
    /// </summary>
    private void ElegirCliente()
    {
        var ventana = new VentanaClientes(_api, _carrito.Cliente, _configuracion.NumeroCaja, Puede(Permiso.Fiar)) { Owner = this };
        if (ventana.ShowDialog() != true)
            return;

        if (ventana.QuitarCliente)
        {
            _carrito.Cliente = null;
            MostrarInfo($"{_actual.Nombre} ya no tiene cliente.");
        }
        else if (ventana.Escogido is { } cliente)
        {
            _carrito.Cliente = cliente;
            MostrarInfo($"Cliente de {_actual.Nombre}: {cliente.Nombre} ({cliente.Documento}).");
        }
        ActualizarTotales();
    }

    /// <summary>Cierra la sesión del administrador que autorizó la venta.</summary>
    private async Task TerminarAutorizacionVentaAsync()
    {
        if (_autorizacionVenta is not { } admin)
            return;
        _autorizacionVenta = null;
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

    /// <summary>
    /// Esc: cancela la venta en pantalla (pregunta si tiene productos). Si hay otras ventas abiertas, además
    /// se cierra su botón y se pasa a otra.
    /// </summary>
    private async Task CancelarVentaAsync()
    {
        if (_carrito.EstaVacio && _ventas.Count == 1)
            return;

        if (!_carrito.EstaVacio && MessageBox.Show(this, $"¿Cancelar {_actual.Nombre} y vaciar el carrito?", "Cancelar venta",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var cancelada = _actual;
        _carrito.Nueva();
        await TerminarAutorizacionVentaAsync();

        var cerrada = await CerrarVentaActualAsync();
        ActualizarTotales();
        MostrarInfo(cerrada
            ? $"{cancelada.Nombre} cerrada. Ahora en {_actual.Nombre}: {_carrito.Total:C0}."
            : $"{cancelada.Nombre} cancelada.");
    }

    /// <summary>
    /// Después de cobrar o cancelar: si hay otras ventas abiertas, cierra el botón de la venta en pantalla
    /// (ya vacía) y pasa a la anterior. Devuelve true si la cerró; si era la única, se queda para seguir vendiendo.
    /// </summary>
    private async Task<bool> CerrarVentaActualAsync()
    {
        if (_ventas.Count < 2)
            return false;

        var cerrar = _actual;
        var indice = _ventas.IndexOf(cerrar);
        await CambiarAAsync(_ventas[indice > 0 ? indice - 1 : 1]);
        _ventas.Remove(cerrar);
        await BorrarRespaldoAsync(cerrar);
        return true;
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

        if (_carrito.Total <= 0)
        {
            MostrarError("La venta está en $0: revise los precios y los descuentos (Ctrl+D) antes de cobrar.");
            return;
        }

        var config = _impresion.Configuracion;
        var subtitulo = $"{_actual.Nombre} · Caja {_configuracion.NumeroCaja} · {_usuario.Nombre} · " +
                        CantidadesVenta(enCobro: true);
        var ventana = new VentanaCobro(_carrito.Total, _carrito.Cliente, EscogerClienteParaFiar, subtitulo,
            config.HayImpresora, config.ImprimirTiquete) { Owner = this };
        if (ventana.ShowDialog() != true)
            return;

        // Si al fiar se escogió el cliente en el cobro, queda en la venta.
        if (ventana.Cliente is { } escogido && escogido.Id != _carrito.Cliente?.Id)
        {
            _carrito.Cliente = escogido;
            ActualizarTotales();
        }

        // Fiado por encima del cupo: se pide la clave de un administrador antes de enviar la venta.
        var autorizacionCredito = await AutorizarCreditoAsync(ventana.Pagos);
        if (autorizacionCredito is { Denegada: true })
            return;

        _cobrando = true;
        TextoEstado.Text = "Guardando venta...";
        try
        {
            var venta = await _api.RegistrarVentaAsync(_carrito.CrearVenta(_configuracion.NumeroCaja, ventana.Pagos,
                _autorizacionVenta?.Api.Token ?? autorizacionCredito?.Admin?.Api.Token));

            _ultimaVenta = venta;
            _carrito.Nueva();
            await TerminarAutorizacionVentaAsync();
            // Si hay otras ventas abiertas, el botón de la cobrada se cierra y se pasa a otra.
            var cerrada = await CerrarVentaActualAsync();
            ActualizarTotales();
            var comoPago = string.Join(" + ", venta.Pagos.Select(p => $"{p.MetodoPago.Nombre()} {p.Valor:C0}"));
            TextoUltimaVenta.Text = $"Venta #{venta.Id}  ·  Total {venta.Total:C0}  ·  {comoPago}";
            TextoCambio.Text = venta.Cambio.ToString("C0");
            PanelUltimaVenta.Visibility = Visibility.Visible;
            MostrarInfo((venta.Cambio > 0
                ? $"Venta #{venta.Id} guardada. Entregue el cambio: {venta.Cambio:C0}."
                : $"Venta #{venta.Id} guardada ({venta.MetodoPago.Nombre()}). No hay cambio.")
                + (cerrada ? $" Ahora en {_actual.Nombre}: {_carrito.Total:C0}." : ""));
            TextoEstado.Text = "Conectado";

            await ImprimirDespuesDeCobrarAsync(venta, ventana.Imprimir);
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.PreciosCambiaron)
        {
            // Un precio cambió mientras se hacía la venta: se actualizan los precios y se avisa.
            TextoEstado.Text = "Conectado";
            await ActualizarPreciosAsync();
            MostrarError("Algunos precios cambiaron y ya se actualizaron. Revise el nuevo total con el cliente y cobre otra vez (F12).");
        }
        catch (ErrorApiException ex) when (EsFaltaAutorizacionComun(ex)
            || (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.DescuentoSinAutorizacion))
        {
            var comun = EsFaltaAutorizacionComun(ex);
            var motivo = comun ? "los productos comunes" : "los descuentos";
            TextoEstado.Text = "Conectado";
            await TerminarAutorizacionVentaAsync();
            _cobrando = false;
            // El servidor no aceptó la autorización (o el permiso que se creía tener): se pide la clave de un administrador.
            await RefrescarPermisosAsync();
            var admin = PedirAdministrador($"Autorizar {motivo} de esta venta. {ex.Message}");
            if (admin is null)
            {
                MostrarError(ex.Message + (comun
                    ? " Quite los productos comunes para poder cobrar sin autorización."
                    : " Sin autorización, quite o baje los descuentos (Ctrl+D) para poder cobrar."));
                return;
            }
            _autorizacionVenta = admin;
            MostrarInfo("Autorización concedida. Presione F12 para cobrar.");
        }
        catch (ErrorApiException ex) when (ex.Estado == HttpStatusCode.Conflict && ex.Titulo == Problemas.CreditoSinAutorizacion)
        {
            // Mientras tanto otra caja le fió o cambió el cupo: al cobrar de nuevo se pide la clave.
            TextoEstado.Text = "Conectado";
            await RefrescarPermisosAsync(); // por si le quitaron el permiso de fiar
            MostrarError(ex.Message + " Presione F12 para cobrar de nuevo.");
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
            if (autorizacionCredito?.Admin is { } admin)
                await admin.TerminarAsync();
            CajaCodigo.Focus();
        }
    }

    private static bool EsFaltaAutorizacionComun(ErrorApiException ex) =>
        ex.Estado == HttpStatusCode.Forbidden && ex.Titulo == Problemas.ComunSinAutorizacion;

    /// <summary>Resultado de revisar el cupo al fiar: el administrador que autorizó (si hizo falta) o si se negó.</summary>
    private sealed record AutorizacionCredito(AutorizacionAdmin? Admin, bool Denegada);

    /// <summary>
    /// Si la venta se fía y con ella el cliente pasa de su cupo, pide la clave de un administrador (con el saldo al día,
    /// por si otra caja le fió). Null si no hace falta autorización.
    /// </summary>
    private async Task<AutorizacionCredito?> AutorizarCreditoAsync(IReadOnlyList<PagoDto> pagos)
    {
        var credito = pagos.Where(p => p.MetodoPago == MetodoPago.Credito).Sum(p => p.Valor);
        // La sesión de un administrador que ya autorizó esta venta también sirve para fiar.
        if (credito <= 0 || _carrito.Cliente is not { } cliente || Puede(Permiso.Fiar) || _autorizacionVenta is not null)
            return null;

        try
        {
            if (await _api.ObtenerClienteAsync(cliente.Id) is { } alDia)
                cliente = alDia;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Sin conexión se usa el saldo que ya se tenía; el servidor lo vuelve a revisar al guardar.
        }

        var quedaria = cliente.Saldo + credito;
        if (quedaria <= cliente.CupoCredito)
            return null;

        var admin = PedirAdministrador($"Fiar a {cliente.Nombre}: debe {cliente.Saldo:C0} y su cupo es {cliente.CupoCredito:C0}. " +
                                       $"Con esta venta quedaría debiendo {quedaria:C0}.", Permiso.Fiar);
        if (admin is null)
        {
            MostrarError($"Sin la clave de un administrador no se puede fiar por encima del cupo de {cliente.Nombre}. " +
                         "Cobre con otro medio o fíe menos (F12).");
            return new AutorizacionCredito(null, Denegada: true);
        }
        return new AutorizacionCredito(admin, Denegada: false);
    }

    /// <summary>Al fiar una venta sin cliente: abre la lista de clientes encima del cobro para escoger quién debe.</summary>
    private Contratos.Clientes.ClienteDto? EscogerClienteParaFiar()
    {
        var encima = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? this;
        var ventana = new VentanaClientes(_api, null, _configuracion.NumeroCaja, Puede(Permiso.Fiar),
            $"Para fiar · {_actual.Nombre} · $ {_carrito.Total.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-CO"))}", _carrito.Total) { Owner = encima };
        return ventana.ShowDialog() == true ? ventana.Escogido : null;
    }

    // ───────────────────────────── Tiquete ─────────────────────────────

    /// <summary>
    /// Después de guardar el cobro, abre el cajón habilitado e imprime solo si se eligió cobrar con recibo.
    /// </summary>
    private async Task ImprimirDespuesDeCobrarAsync(VentaDto venta, bool imprimir)
    {
        var config = _impresion.Configuracion;
        if (!config.HayImpresora)
            return;

        var abrirCajon = config.AbrirCajon;
        try
        {
            if (imprimir)
                await _impresion.ImprimirVentaAsync(venta, _usuario.Nombre, abrirCajon);
            else if (abrirCajon)
                await _impresion.AbrirCajonAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            var cambio = venta.Cambio > 0 ? $" Entregue el cambio: {venta.Cambio:C0}." : "";
            var accion = imprimir ? "emitir el recibo" : "abrir el cajón";
            var ayuda = imprimir ? " Revise la impresora y presione F5 para reimprimir." : " Revise la conexión del cajón.";
            MostrarError($"Venta #{venta.Id} guardada.{cambio} No se pudo {accion}: {ex.Message}.{ayuda}");
        }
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
            if (linea.Comun is { } comun)
            {
                linea.Producto = linea.Producto with { PorcentajeIva = _cobraIva ? comun.PorcentajeIva : 0m };
                continue;
            }
            try
            {
                var actual = await _api.ObtenerProductoAsync(linea.ProductoId);
                if (actual is not null && _carrito.ActualizarProducto(linea, ParaVender(actual)))
                    MostrarError($"{linea.Nombre}: se quitó el descuento porque el precio bajó y ya era mayor que lo que vale.");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                // Si falla uno, se deja como estaba; el servidor volverá a revisar al cobrar.
            }
        }
        ActualizarTotales();
    }

    /// <summary>El producto como se vende: si el negocio no cobra IVA, con IVA 0 % (el precio no cambia).</summary>
    private ProductoDto ParaVender(ProductoDto producto) => _cobraIva ? producto : producto with { PorcentajeIva = 0 };

    // ───────────────────────────── Pantalla ─────────────────────────────

    private void ActualizarTotales()
    {
        TextoTotal.Text = _carrito.Total.ToString("C0");
        var articulos = CantidadesVenta();
        TextoArticulos.Text = articulos;
        TextoSubtotal.Text = ImporteTotales(_carrito.Subtotal);
        TextoIvaTotal.Text = ImporteTotales(_carrito.TotalIva);
        // Sin IVA (el negocio no lo cobra) no se muestran el subtotal sin IVA ni el total de IVA.
        var verIva = _cobraIva || _carrito.TotalIva > 0;
        BloqueSubtotal.Visibility = BloqueIvaTotal.Visibility = ColumnaIva.Visibility = verIva ? Visibility.Visible : Visibility.Collapsed;
        TablaCarrito.Tag = verIva;
        var descuentos = _carrito.TotalDescuento;
        FilaDescuentos.Visibility = descuentos > 0 ? Visibility.Visible : Visibility.Collapsed;
        BotonCancelarVenta.IsEnabled = !_carrito.EstaVacio;
        BotonReimprimir.IsEnabled = _ultimaVenta is not null;
        PanelVacio.Visibility = _carrito.EstaVacio ? Visibility.Visible : Visibility.Collapsed;
        TextoReciboVenta.Text = $"{_actual.Nombre.ToUpperInvariant()} · PRODUCTOS";
        var lineas = _carrito.Lineas.Count == 1 ? "1 línea" : $"{_carrito.Lineas.Count} líneas";
        TextoReciboInfo.Text = $"{lineas} · {articulos}" + (_carrito.Cliente is { } cliente ? $" · {cliente.Nombre}" : "");
        for (var i = 0; i < _carrito.Lineas.Count; i++)
            _carrito.Lineas[i].Numero = i + 1;
        TextoDescuentos.Text = "-" + descuentos.ToString("C0");
        TextoIvaTarifas.Text = string.Join(" · ", _carrito.DesgloseIva.Where(r => r.Porcentaje > 0 && r.Iva > 0)
            .OrderByDescending(r => r.Porcentaje).Select(r => $"{r.Porcentaje:0.##} %: {ImporteTotales(r.Iva)}"));
        TextoIvaTarifas.Visibility = TextoIvaTarifas.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        ActualizarPestanas();
        TextoVentaEnCurso.Text = $"{_actual.Nombre} · {_carrito.Total:C0}";
    }

    private static string ImporteTotales(decimal valor) => valor.ToString(valor == 0 ? "C0" : "C2");

    private string CantidadesVenta(bool enCobro = false)
    {
        var unidades = _carrito.Unidades;
        var kilos = _carrito.Kilos;
        if (kilos > 0)
            return unidades > 0 ? $"{unidades:0.###} und. + {kilos:0.###} kg" : $"{kilos:0.###} kg";
        return enCobro ? $"{unidades:0.###} artículo{(unidades == 1 ? "" : "s")}" : $"{unidades:0.###}";
    }

    private void MostrarInfo(string mensaje)
    {
        TextoMensaje.Foreground = (Brush)FindResource("AcentoTexto");
        BordeMensaje.Background = (Brush)FindResource("AcentoMuySuave");
        TextoMensaje.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoMensaje.Foreground = (Brush)FindResource("Rojo");
        BordeMensaje.Background = (Brush)FindResource("RojoSuave");
        TextoMensaje.Text = mensaje;
    }

    /// <summary>
    /// Antes de cerrar, las ventas sin cobrar que no tienen copia en el servidor (la de pantalla, normalmente)
    /// se guardan allá: vuelven a aparecer al abrir esta caja.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Al salir (F7, cerrar sesión o cerrar la ventana) con el turno abierto, se ofrece hacer el cierre de caja.
        if (_turno is { } turno && !_turnoPreguntado && !_cerrarSinPreguntar)
        {
            e.Cancel = true;
            var salida = Resultado;
            Resultado = ResultadoCaja.Salir; // por si se cancela
            var respuesta = MessageBox.Show(this,
                $"Su turno de la caja {turno.NumeroCaja} sigue abierto (desde las {turno.AbiertoEl.ToLocalTime():h:mm tt}).\n\n" +
                "¿Hacer el cierre de caja ahora?\n\n" +
                "Sí: cuenta el dinero y cierra el turno.\n" +
                "No: sale y el turno queda abierto (para seguir después).\n" +
                "Cancelar: sigue en la caja.",
                "Cerrar turno", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (respuesta == MessageBoxResult.Yes)
            {
                _salidaDespuesDelCierre = salida;
                Dispatcher.InvokeAsync(() => Ejecutar(AbrirOCerrarTurnoAsync));
            }
            else if (respuesta == MessageBoxResult.No)
            {
                _turnoPreguntado = true;
                Resultado = salida;
                Dispatcher.InvokeAsync(Close);
            }
            base.OnClosing(e);
            return;
        }

        // Una página con cambios sin guardar (un producto a medio editar) pregunta antes.
        if (_pagina is { } pagina)
        {
            if (!pagina.PuedeSalir())
            {
                e.Cancel = true;
                Resultado = ResultadoCaja.Salir;
                _turnoPreguntado = false; // se canceló la salida: la próxima vez se vuelve a preguntar
                base.OnClosing(e);
                return;
            }
            pagina.AlSalir();
            _pagina = null;
            var admin = _adminPagina;
            _adminPagina = null;
            if (admin is not null)
                _ = admin.TerminarAsync();
        }

        var sinGuardar = _ventas.Where(v => !v.Carrito.EstaVacio && v.RespaldoId is null).ToList();
        if (!_cerrarSinPreguntar && sinGuardar.Count > 0)
        {
            e.Cancel = true;
            var sinCobrar = _ventas.Count(v => !v.Carrito.EstaVacio);
            if (MessageBox.Show(this,
                    $"Hay {sinCobrar} venta(s) sin cobrar. Quedarán guardadas y volverán a aparecer al abrir esta caja.\n\n¿Cerrar?",
                    "Cerrar caja", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                _ = GuardarYCerrarAsync(sinGuardar);
            else
            {
                Resultado = ResultadoCaja.Salir; // por si venía de F7 (cambiar usuario)
                _turnoPreguntado = false;
            }
            base.OnClosing(e);
            return;
        }

        _ = TerminarAutorizacionVentaAsync();
        base.OnClosing(e);
    }

    private async Task GuardarYCerrarAsync(IReadOnlyList<VentaAbierta> ventas)
    {
        var fallaron = new List<string>();
        foreach (var venta in ventas)
            if (!await GuardarRespaldoAsync(venta))
                fallaron.Add(venta.Nombre);

        if (fallaron.Count > 0 && MessageBox.Show(this,
                $"No se pudieron guardar en el servidor: {string.Join(", ", fallaron)}. Si cierra, se pierden.\n\n¿Cerrar de todas formas?",
                "Cerrar caja", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            Resultado = ResultadoCaja.Salir;
            _turnoPreguntado = false;
            return;
        }

        _cerrarSinPreguntar = true;
        Close();
    }

}
