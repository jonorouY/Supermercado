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
/// o la misma del último cierre de esta caja (F2).
/// </summary>
public partial class VentanaAbrirTurno : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");
    private static readonly decimal[] BasesRapidas = [100_000m, 200_000m, 300_000m, 500_000m];

    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(20) };
    private UltimoCierreDto? _ultimo;
    private bool _ocupado;

    public VentanaAbrirTurno(ClienteApi api, int numeroCaja, UsuarioDto usuario)
    {
        InitializeComponent();
        _api = api;
        _numeroCaja = numeroCaja;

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
        Closed += (_, _) => _reloj.Stop();
        MostrarUltimo();
    }

    public TurnoDto? Turno { get; private set; }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBase.Focus();
        try
        {
            _ultimo = (await _api.TurnoActualAsync(_numeroCaja)).UltimoCierreDeEstaCaja;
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
        var hay = _ultimo is not null;
        PanelUltimo.Visibility = hay ? Visibility.Visible : Visibility.Collapsed;
        AtajoMismaBase.Text = hay ? "F2" : "";
        AtajoMismaBaseTexto.Text = hay ? " misma base del último cierre      " : "";
        if (_ultimo is not { } u)
            return;

        var cuando = u.CerradoEl.ToLocalTime();
        var dia = cuando.Date == DateTime.Today ? "hoy"
            : cuando.Date == DateTime.Today.AddDays(-1) ? "ayer"
            : cuando.ToString("dd/MM/yyyy", Colombia);
        TextoUltimo.Text = $"{u.Cajero} · {dia} {cuando.ToString("h:mm tt", Colombia)} · Base {Pesos(u.BaseInicial)}";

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
        CajaBase.Text = valor.ToString("N0", Colombia);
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

    private static string Pesos(decimal valor) => "$ " + valor.ToString("N0", Colombia);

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
            case Key.Enter: Abrir(); break;
            case Key.Escape: DialogResult = false; break;
            case Key.F2 when _ultimo is { } u: PonerBase(u.BaseInicial); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Salir_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void MismaBase_Click(object sender, RoutedEventArgs e)
    {
        if (_ultimo is { } u)
            PonerBase(u.BaseInicial);
    }

    private void Abrir_Click(object sender, RoutedEventArgs e) => Abrir();

    private async void Abrir()
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if (LeerBase() is not { } baseInicial)
        {
            Error("Escriba la base, por ejemplo 100000 o 100.000. Si no hay dinero, escriba 0.");
            return;
        }

        var datos = new AbrirTurnoDto(_numeroCaja, baseInicial);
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
            DialogResult = true;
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
        CajaBase.Focus();
        CajaBase.SelectAll();
    }
}
