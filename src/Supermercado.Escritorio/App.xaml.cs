using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Markup;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Ventanas;

namespace Supermercado.Escritorio;

/// <summary>
/// Arranque de la caja: conectar con el servidor → ingresar (usuario y contraseña) → abrir o continuar
/// el turno → pantalla de venta. Al cambiar de usuario (F7) o cerrar el turno (F6) vuelve a pedir ingreso.
/// </summary>
public partial class App : Application
{
    private ConfiguracionCliente _configuracion = new();
    private ClienteApi? _api;

    private int NumeroCaja => _configuracion.NumeroCaja;

    protected override void OnStartup(StartupEventArgs e)
    {
        AplicarCulturaColombiana();

        // Todas las ventanas con el ícono de Afin POS y el fondo del tema (las que no tienen uno propio).
        var icono = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Recursos/afin-pos.png"));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is not Window ventana)
                return;
            ventana.Icon ??= icono;
            if (ventana.ReadLocalValue(Window.BackgroundProperty) == DependencyProperty.UnsetValue)
                ventana.Background = (System.Windows.Media.Brush)FindResource("Fondo");
        }));

        // Un error inesperado no debe cerrar la caja de golpe (se perdería la venta en pantalla): se guarda en
        // el registro, se avisa y el programa sigue.
        DispatcherUnhandledException += (_, args) =>
        {
            Registrar(args.Exception);

            // Si el mismo problema se repite sin parar (por ejemplo, al dibujar la pantalla), seguir no sirve:
            // se avisa una vez y se deja que el programa se cierre.
            var ahora = DateTime.UtcNow;
            _erroresRecientes.Enqueue(ahora);
            while (_erroresRecientes.Count > 0 && ahora - _erroresRecientes.Peek() > VentanaErrores)
                _erroresRecientes.Dequeue();
            if (_erroresRecientes.Count > MaximoErroresSeguidos)
            {
                if (!_cerrandoPorErrores)
                {
                    _cerrandoPorErrores = true;
                    MessageBox.Show("La caja tuvo muchos errores seguidos y se va a cerrar. Ábrala de nuevo; las ventas " +
                                    "abiertas en otros botones se recuperan. Si se repite, avise al soporte.",
                                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return; // sin Handled: el programa se cierra
            }

            args.Handled = true;
            if (_mostrandoError)
                return; // ya hay un aviso abierto: no se apilan
            _mostrandoError = true;
            try
            {
                MessageBox.Show(
                    "Ocurrió un error inesperado, pero la caja sigue funcionando. Revise que la última acción se haya hecho " +
                    $"y, si se repite, avise al soporte.\n\nDetalle: {args.Exception.Message}",
                    "Error inesperado", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _mostrandoError = false;
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Registrar(args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
        Dispatcher.InvokeAsync(IniciarAsync);
    }

    private static void AplicarCulturaColombiana()
    {
        // GetCultureInfo devuelve la cultura sin las personalizaciones regionales de Windows.
        var cultura = CultureInfo.GetCultureInfo("es-CO");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = cultura;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = cultura;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(cultura.IetfLanguageTag)));
    }

    private static readonly TimeSpan VentanaErrores = TimeSpan.FromSeconds(10);
    private const int MaximoErroresSeguidos = 5;
    private readonly Queue<DateTime> _erroresRecientes = new();
    private bool _mostrandoError;
    private bool _cerrandoPorErrores;

    /// <summary>Dónde queda el registro de errores: en la carpeta del usuario (se puede escribir aunque el programa
    /// esté instalado en "Archivos de programa").</summary>
    public static string RutaRegistro => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Supermercado", "errores.log");

    /// <summary>Escribe el error en el registro (para el soporte). Si no se puede, se ignora.</summary>
    private static void Registrar(Exception ex)
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RutaRegistro)!);
            System.IO.File.AppendAllText(RutaRegistro, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (Exception)
        {
            // Sin registro: no hay más que hacer.
        }
    }

    private async Task IniciarAsync()
    {
        try
        {
            _configuracion = ConfiguracionCliente.Cargar();
            _api = new ClienteApi(_configuracion);

            if (!await EsperarServidorAsync(_api))
                return;

            while (true)
            {
                var sesion = await IngresarAsync(_api);
                if (sesion is null)
                    return; // salió desde la ventana de ingreso

                var (continuar, turno) = await PrepararTurnoAsync(_api, sesion.Usuario);
                if (!continuar)
                {
                    await _api.CerrarSesionAsync();
                    continue;
                }

                var caja = new MainWindow(_api, _configuracion, sesion.Usuario, turno);
                caja.ShowDialog();
                await _api.CerrarSesionAsync();

                if (caja.Resultado == ResultadoCaja.Salir)
                    return;
            }
        }
        catch (Exception ex)
        {
            Registrar(ex);
            MessageBox.Show("Ocurrió un error inesperado y la caja se va a cerrar:\n\n" + ex.Message,
                "Afin POS", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _api?.Dispose();
            Shutdown();
        }
    }

    /// <summary>Revisa que el servidor esté encendido. Si no, deja reintentar.</summary>
    private static async Task<bool> EsperarServidorAsync(ClienteApi api)
    {
        while (!await api.ServidorDisponibleAsync())
        {
            var respuesta = MessageBox.Show(
                $"No se pudo conectar con el servidor en {api.Servidor}\n\n" +
                "Revise que el programa servidor esté abierto en el PC principal y que la dirección " +
                $"en {ConfiguracionCliente.NombreArchivo} sea la correcta.\n\n¿Intentar de nuevo?",
                "Sin conexión", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (respuesta != MessageBoxResult.Yes)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Pide usuario y contraseña. La primera vez (sin usuarios) pide crear el administrador.
    /// Si el usuario tiene una contraseña temporal, la debe cambiar antes de seguir.
    /// </summary>
    private async Task<SesionDto?> IngresarAsync(ClienteApi api)
    {
        while (true)
        {
            SesionDto? sesion;
            string? claveEscrita = null;

            EstadoSesionDto estado;
            try
            {
                estado = await api.EstadoSesionAsync();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                if (!await EsperarServidorAsync(api))
                    return null;
                continue;
            }

            if (!estado.HayUsuarios)
            {
                var inicial = new VentanaAdministradorInicial(api);
                if (inicial.ShowDialog() != true)
                    return null;
                sesion = inicial.Sesion;
            }
            else
            {
                var ingreso = new VentanaIngreso(api, NumeroCaja);
                if (ingreso.ShowDialog() != true)
                    return null;
                sesion = ingreso.Sesion;
                claveEscrita = ingreso.ClaveEscrita;
            }

            if (sesion is null)
                continue;

            if (sesion.Usuario.DebeCambiarClave)
            {
                var cambio = new VentanaCambiarClave(api, sesion.Usuario, claveEscrita);
                if (cambio.ShowDialog() != true)
                {
                    await api.CerrarSesionAsync();
                    continue;
                }
                sesion = sesion with { Usuario = sesion.Usuario with { DebeCambiarClave = false } };
            }

            return sesion;
        }
    }

    /// <summary>
    /// Busca o abre el turno del usuario en esta caja. Devuelve continuar = false para volver a la
    /// ventana de ingreso. Un administrador puede entrar sin turno (turno = null) solo para administrar.
    /// </summary>
    private async Task<(bool Continuar, TurnoDto? Turno)> PrepararTurnoAsync(ClienteApi api, UsuarioDto usuario)
    {
        var esAdmin = usuario.Rol == Rol.Administrador;

        while (true)
        {
            TurnoActualDto actual;
            try
            {
                actual = await api.TurnoActualAsync(NumeroCaja);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                MessageBox.Show("No se pudo consultar el turno de la caja: " + ex.Message, "Turno",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return (false, null);
            }

            // 1. Su propio turno abierto en esta caja: sigue vendiendo en él.
            if (actual.TurnoDelUsuario is { } propio && propio.NumeroCaja == NumeroCaja)
                return (true, propio);

            // 2. Su turno abierto está en otra caja.
            if (actual.TurnoDelUsuario is { } enOtraCaja)
            {
                if (!PreguntarCierre(enOtraCaja,
                        $"Usted tiene un turno abierto en la caja {enOtraCaja.NumeroCaja}. " +
                        "Cada usuario puede tener un solo turno abierto.\n\n¿Hacer el cierre de ese turno ahora, desde aquí?",
                        puedeCerrar: true))
                    return (esAdmin, null);
                continue;
            }

            // 3. Esta caja tiene un turno abierto de otra persona.
            if (actual.TurnoDeEstaCaja is { } ajeno)
            {
                var mensaje = $"La caja {NumeroCaja} tiene un turno abierto de {ajeno.Cajero} " +
                              $"desde el {ajeno.AbiertoEl.ToLocalTime():dd/MM/yyyy h:mm tt}".TrimEnd('.') + ".";
                if (!PreguntarCierre(ajeno,
                        esAdmin
                            ? mensaje + "\n\n¿Hacer el cierre de ese turno ahora? (cuente el dinero de la caja)"
                            : mensaje + $"\n\n{ajeno.Cajero} o un administrador deben hacer el cierre antes de que usted pueda vender aquí.",
                        puedeCerrar: esAdmin))
                    return (esAdmin, null);
                continue;
            }

            // 4. No hay turno: se abre uno.
            try
            {
                if (await api.ObtenerLicenciaAsync() is { Valida: false } licencia)
                {
                    MessageBox.Show(licencia.Mensaje, "Licencia de Afin POS",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return (esAdmin, null);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                MessageBox.Show("No se pudo consultar la licencia: " + ex.Message, "Licencia de Afin POS",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return (esAdmin, null);
            }
            var abrir = new VentanaAbrirTurno(api, NumeroCaja, usuario);
            if (abrir.ShowDialog() == true && abrir.Turno is not null)
                return (true, abrir.Turno);

            return (esAdmin, null); // el administrador puede entrar sin turno
        }
    }

    /// <summary>Muestra el mensaje y, si se puede y el usuario acepta, abre el cierre de ese turno.</summary>
    private static bool PreguntarCierre(TurnoDto turno, string mensaje, bool puedeCerrar)
    {
        if (!puedeCerrar)
        {
            MessageBox.Show(mensaje, "Caja ocupada", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (MessageBox.Show(mensaje, "Turno abierto", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return false;

        var api = ((App)Current)._api!;
        AbrirCierreEnVentana(api, turno);
        return true; // vuelve a revisar el estado (se haya cerrado o no)
    }

    /// <summary>
    /// El cierre de un turno pendiente, antes de entrar a la caja: la misma página del cierre, sola en una ventana.
    /// </summary>
    private static void AbrirCierreEnVentana(ClienteApi api, TurnoDto turno)
    {
        var pagina = new Paginas.PaginaCierre(api, new Impresion.ServicioImpresion(api), turno);
        var ventana = new Window
        {
            Title = "Cierre de caja",
            Content = new System.Windows.Controls.Border { Padding = new Thickness(32, 24, 32, 20), Child = pagina },
            Background = (System.Windows.Media.Brush)Current.FindResource("Fondo"),
            Width = 1500,
            Height = 950,
            WindowState = WindowState.Maximized,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        pagina.Volver += ventana.Close;
        pagina.Terminado += _ => ventana.Close();
        ventana.PreviewKeyDown += (_, e) =>
        {
            if (pagina.ManejarTecla(e))
                e.Handled = true;
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                e.Handled = true;
                ventana.Close();
            }
        };
        ventana.Closing += (_, e) => e.Cancel = !pagina.PuedeSalir();
        ventana.Loaded += (_, _) => ventana.Dispatcher.BeginInvoke(pagina.Enfocar, System.Windows.Threading.DispatcherPriority.Loaded);
        ventana.ShowDialog();
    }

}
