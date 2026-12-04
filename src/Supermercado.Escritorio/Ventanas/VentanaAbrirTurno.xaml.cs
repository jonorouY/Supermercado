using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Al empezar, el cajero escribe con cuánto dinero (base) arranca la caja: a mano, con una base rápida,
/// o con el efectivo contado en el último cierre de esta caja (F2).
/// </summary>
public partial class VentanaAbrirTurno : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");
    private static readonly decimal[] BasesRapidas = [100_000m, 200_000m, 300_000m, 500_000m];

    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(20) };
    private bool _puedeDefinirBase;
    private ClienteApi? _autorizacionBase;
    private UltimoCierreDto? _ultimo;
    private bool _ocupado;
    private bool PuedeEscribirBase => _puedeDefinirBase || _autorizacionBase?.Token is not null;

    public VentanaAbrirTurno(ClienteApi api, int numeroCaja, UsuarioDto usuario)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaBase);
        _api = api;
        _numeroCaja = numeroCaja;
        _puedeDefinirBase = usuario.Puede(Permiso.DefinirBaseInicial);

        TextoCaja.Text = $"Caja {numeroCaja}";
        TextoUsuario.Text = usuario.Nombre;
        TextoRol.Text = usuario.Rol == Rol.Administrador ? "  ·  Administrador" : "  ·  Cajero";
        // El administrador puede entrar sin turno, solo para administrar productos y usuarios.
        if (usuario.Rol == Rol.Administrador)
        {
            TextoSalirArriba.Text = TextoSalirAbajo.Text = "Entrar sin turno";
            TextoSalirDetalle.Text = "Abre el programa sin turno de caja";
            AtajoSalir.Text = " entrar sin turno";
        }

        CrearBasesRapidas();
        MostrarFecha();
        _reloj.Tick += (_, _) => MostrarFecha();
        _reloj.Start();
        Closed += async (_, _) =>
        {
            _reloj.Stop();
            await CerrarAutorizacionAsync(_autorizacionBase);
        };
        ActualizarAccesoBase();
    }

    public TurnoDto? Turno { get; private set; }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (PuedeEscribirBase)
            CajaBase.Focus();
        else
            BotonAutorizarBase.Focus();
        await CargarUltimoCierreAsync(_autorizacionBase ?? _api);
    }

    private async Task CargarUltimoCierreAsync(ClienteApi api)
    {
        try
        {
            var cierre = (await api.TurnoActualAsync(_numeroCaja)).UltimoCierreDeEstaCaja;
            if (api == (_autorizacionBase ?? _api))
                _ultimo = cierre;
            MostrarUltimo();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Sin el último cierre se puede abrir igual.
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private void MostrarFecha() => TextoFecha.Text = "Hoy " + DateTime.Now.ToString("dd/MM/yyyy · h:mm tt", Colombia);

    private void MostrarUltimo()
    {
        var hay = PuedeEscribirBase && _ultimo?.EfectivoContado is not null;
        PanelUltimo.Visibility = hay ? Visibility.Visible : Visibility.Collapsed;
        AtajoMismaBase.Text = hay ? "F2" : "";
        AtajoMismaBaseTexto.Text = hay ? " usar efectivo del último cierre      " : "";
        if (!hay || _ultimo is not { EfectivoContado: { } contado } u)
            return;

        var cuando = u.CerradoEl.ToLocalTime();
        var dia = cuando.Date == DateTime.Today ? "hoy"
            : cuando.Date == DateTime.Today.AddDays(-1) ? "ayer"
            : cuando.ToString("dd/MM/yyyy", Colombia);
        TextoUltimo.Text = $"{u.Cajero} · {dia} {cuando.ToString("h:mm tt", Colombia)} · Efectivo contado {Pesos(contado)}";

        var diferencia = u.Diferencia ?? 0;
        TextoUltimoDiferencia.Text = u.Diferencia is null ? ""
            : diferencia == 0 ? " · Cuadró exacto"
            : diferencia > 0 ? $" · Sobraron {Pesos(diferencia)}"
            : $" · Faltaron {Pesos(-diferencia)}";
        TextoUltimoDiferencia.Foreground = (Brush)FindResource(diferencia < 0 ? "Rojo" : "Exito");
    }

    private void CrearBasesRapidas()
    {
        foreach (var valor in BasesRapidas)
        {
            var boton = new Button { Style = (Style)FindResource("BotonBase"), Content = Pesos(valor), Tag = valor };
            boton.Click += (_, _) => PonerBase(valor);
            PanelBases.Children.Add(boton);
        }
    }

    /// <summary>La base rápida que coincide con lo escrito se pone negra.</summary>
    private void MarcarBaseRapida()
    {
        var escrita = LeerBase();
        foreach (var boton in PanelBases.Children.OfType<Button>())
        {
            var escogida = escrita == (decimal)boton.Tag;
            boton.Background = (Brush)FindResource(escogida ? "Oscuro" : "Chip");
            boton.Foreground = escogida ? Brushes.White : (Brush)FindResource("Texto");
        }
    }

    private void PonerBase(decimal valor, bool enfocar = true)
    {
        if (_ocupado || !PuedeEscribirBase)
            return;

        CajaBase.Text = Numeros.MostrarPrecio(valor);
        TextoError.Text = "";
        if (enfocar)
        {
            CajaBase.Focus();
            CajaBase.CaretIndex = CajaBase.Text.Length;
        }
    }

    private decimal? LeerBase() =>
        !string.IsNullOrWhiteSpace(CajaBase.Text) && Numeros.IntentarLeerPrecio(CajaBase.Text, out var valor) ? valor : null;

    private void CajaBase_TextChanged(object sender, TextChangedEventArgs e) => MarcarBaseRapida();

    private static string Pesos(decimal valor) => "$ " + Numeros.MostrarPrecio(valor);

    private void ActualizarAccesoBase()
    {
        CajaBase.IsReadOnly = !PuedeEscribirBase;
        if (!PuedeEscribirBase)
            CajaBase.Text = "0";
        InstruccionBase.Text = PuedeEscribirBase ? "Escriba la base y presione " : "Para abrir con $0, presione ";
        BloqueBasesRapidas.Visibility = PuedeEscribirBase ? Visibility.Visible : Visibility.Collapsed;
        BotonAutorizarBase.Visibility = _puedeDefinirBase ? Visibility.Collapsed : Visibility.Visible;
        BotonAutorizarBase.Content = PuedeEscribirBase ? "Renovar autorización" : "Autorizar base";
        TextoBase.Text = PuedeEscribirBase
            ? "Base: dinero en efectivo con el que empieza la caja"
            : "Si hay efectivo inicial, pida autorización. Si la caja está vacía, puede abrir con $0.";
        MostrarUltimo();
    }

    private async void AutorizarBase_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _puedeDefinirBase)
            return;

        var api = new ClienteApi(new ConfiguracionCliente { ServidorUrl = _api.Servidor.ToString(), NumeroCaja = _numeroCaja });
        var ingreso = new VentanaIngreso(api, _numeroCaja, soloAdministrador: true,
            motivo: "Autorizar la base inicial de este turno.") { Owner = this };
        if (ingreso.ShowDialog() != true)
        {
            api.Dispose();
            return;
        }

        var anterior = _autorizacionBase;
        _autorizacionBase = api;
        ActualizarAccesoBase();
        CajaBase.Focus();
        CajaBase.SelectAll();
        await CargarUltimoCierreAsync(api);
        await CerrarAutorizacionAsync(anterior);
    }

    private static async Task CerrarAutorizacionAsync(ClienteApi? api)
    {
        if (api is null)
            return;

        using (api)
            await api.CerrarSesionAsync();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_ocupado)
            e.Cancel = true;
    }

    // ───────────────────────────── Teclas y botones ─────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Enter when BotonAutorizarBase.IsKeyboardFocusWithin: return;
            case Key.Enter: Abrir(); break;
            case Key.Escape: DialogResult = false; break;
            case Key.F2 when PuedeEscribirBase && _ultimo?.EfectivoContado is { } contado: PonerBase(contado); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Salir_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            DialogResult = false;
    }

    private void MismaBase_Click(object sender, RoutedEventArgs e)
    {
        if (_ultimo?.EfectivoContado is { } contado)
            PonerBase(contado);
    }

    private void Abrir_Click(object sender, RoutedEventArgs e) => Abrir();

    private async void Abrir()
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if ((PuedeEscribirBase ? LeerBase() : 0m) is not { } baseInicial)
        {
            Error("Escriba la base, por ejemplo 100000 o 100.000. Si no hay dinero, escriba 0.");
            return;
        }

        var datos = new AbrirTurnoDto(_numeroCaja, baseInicial, _autorizacionBase?.Token);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            Error(string.Join("\n", errores.Values.SelectMany(v => v)));
            return;
        }

        _ocupado = true;
        BotonAbrir.IsEnabled = false;
        try
        {
            Turno = await _api.AbrirTurnoAsync(datos);
            _ocupado = false;
            DialogResult = true;
        }
        catch (ErrorApiException ex) when (ex.Estado == System.Net.HttpStatusCode.Forbidden && baseInicial > 0)
        {
            var anterior = _autorizacionBase;
            _autorizacionBase = null;
            _puedeDefinirBase = false;
            ActualizarAccesoBase();
            Error(ex.Message);
            await CerrarAutorizacionAsync(anterior);
        }
        catch (ErrorApiException ex)
        {
            Error(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor. Intente de nuevo.");
        }
        finally
        {
            _ocupado = false;
            BotonAbrir.IsEnabled = true;
        }
    }

    private void Error(string mensaje)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        if (PuedeEscribirBase)
        {
            CajaBase.Focus();
            CajaBase.SelectAll();
        }
        else
            BotonAutorizarBase.Focus();
    }
}
