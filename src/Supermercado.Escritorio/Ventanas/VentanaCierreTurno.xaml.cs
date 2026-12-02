using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Cierre de caja (F6). Primero el cajero cuenta el dinero sin saber cuánto debería haber
/// (así el conteo es honesto); al cerrar, el programa muestra el resumen y si la caja cuadra,
/// sobra o falta dinero.
/// </summary>
public partial class VentanaCierreTurno : Window
{
    private readonly ClienteApi _api;
    private readonly TurnoDto _turno;
    private bool _ocupado;

    public VentanaCierreTurno(ClienteApi api, TurnoDto turno)
    {
        InitializeComponent();
        _api = api;
        _turno = turno;
        TextoDetalle.Text = $"Caja {turno.NumeroCaja}  ·  {turno.Cajero}  ·  Abierto el {turno.AbiertoEl.ToLocalTime():dd/MM/yyyy h:mm tt}\n" +
                            $"Base inicial: {turno.BaseInicial:C0}";
    }

    /// <summary>El turno ya cerrado, con el cuadre.</summary>
    public TurnoDto? Cerrado { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaContado.Focus();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // En el resumen, Enter o Esc terminan.
        if (Cerrado is not null && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            DialogResult = true;
            return;
        }
        // Enter en el conteo pasa a observaciones; en observaciones, cierra.
        if (e.Key == Key.Enter && CajaContado.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            CajaObservaciones.Focus();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private async void Cerrar_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if (string.IsNullOrWhiteSpace(CajaContado.Text) || !Numeros.IntentarLeerPrecio(CajaContado.Text, out var contado))
        {
            Error("Escriba el total contado, por ejemplo 350000 o 350.000.");
            return;
        }

        var datos = new CerrarTurnoDto(contado, CajaObservaciones.Text);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            Error(string.Join("\n", errores.Values.SelectMany(v => v)));
            return;
        }

        if (MessageBox.Show(this, $"¿Cerrar el turno con {contado:C0} contados?\n\nDespués de cerrar ya no se puede vender en este turno.",
                "Cerrar turno", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            CajaContado.Focus();
            return;
        }

        _ocupado = true;
        BotonCerrar.IsEnabled = false;
        try
        {
            Cerrado = await _api.CerrarTurnoAsync(_turno.Id, datos);
            MostrarResumen(Cerrado);
        }
        catch (ErrorApiException ex)
        {
            Error(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor. Intente de nuevo (si alcanzó a cerrarse, le avisará).");
        }
        finally
        {
            _ocupado = false;
            BotonCerrar.IsEnabled = true;
        }
    }

    private void MostrarResumen(TurnoDto t)
    {
        TextoTitulo.Text = "Turno cerrado";
        TextoDetalle.Text = $"Caja {t.NumeroCaja}  ·  {t.Cajero}\n" +
                            $"De {t.AbiertoEl.ToLocalTime():dd/MM/yyyy h:mm tt} a {t.CerradoEl?.ToLocalTime():dd/MM/yyyy h:mm tt}" +
                            (t.CerradoPor is not null && t.CerradoPor != t.Cajero ? $"  ·  Cerró: {t.CerradoPor}" : "");
        PanelConteo.Visibility = Visibility.Collapsed;
        PanelResumen.Visibility = Visibility.Visible;

        Fila("Ventas realizadas", t.CantidadVentas.ToString("N0"));
        Fila("Total vendido", t.TotalVentas.ToString("C0"), negrita: true);
        Fila("  IVA incluido", t.TotalIva.ToString("C0"));
        if (t.CantidadAnuladas > 0)
            Fila($"  Ventas anuladas ({t.CantidadAnuladas}, no suman)", t.TotalAnulado.ToString("C0"));
        if (t.TotalIngresos > 0)
            Fila("  + Ingresos a la caja", t.TotalIngresos.ToString("C0"));
        if (t.TotalRetiros > 0)
            Fila("  − Retiros", t.TotalRetiros.ToString("C0"));
        if (t.TotalGastos > 0)
            Fila("  − Gastos", t.TotalGastos.ToString("C0"));

        // Tarjeta y transferencias no están en la caja: se revisan contra el datáfono y las apps.
        var otros = t.PorMetodoPago.Where(m => m.MetodoPago is not (MetodoPago.Efectivo or MetodoPago.Credito)).ToList();
        if (otros.Count > 0)
        {
            Fila("", "");
            Fila("Otros medios (revisar en datáfono / apps)", "", negrita: true);
            foreach (var m in otros)
                Fila($"  {m.MetodoPago.Nombre()} ({m.CantidadVentas})", m.Total.ToString("C0"));
            Fila("  Total otros medios", t.OtrosMedios.ToString("C0"), negrita: true);
        }

        // Fiado: no entró dinero, los clientes quedaron debiendo. Abonos: lo que pagaron de sus deudas.
        if (t.TotalFiado > 0 || t.TotalAbonos > 0)
        {
            Fila("", "");
            Fila("Crédito (fiado)", "", negrita: true);
            if (t.TotalFiado > 0)
                Fila("  Fiado en el turno (no entró dinero)", t.TotalFiado.ToString("C0"));
            if (t.TotalAbonos > 0)
                Fila("  Abonos recibidos", t.TotalAbonos.ToString("C0"));
        }

        Fila("", "");
        Fila("Efectivo en la caja", "", negrita: true);
        Fila("  Base inicial", t.BaseInicial.ToString("C0"));
        Fila("+ Ventas en efectivo", (t.EfectivoEsperado - t.BaseInicial - t.AbonosEfectivo - t.TotalIngresos + t.TotalRetiros + t.TotalGastos)?.ToString("C0") ?? "-");
        if (t.AbonosEfectivo > 0)
            Fila("+ Abonos en efectivo", t.AbonosEfectivo.ToString("C0"));
        if (t.TotalIngresos > 0 || t.TotalRetiros > 0 || t.TotalGastos > 0)
            Fila("± Ingresos, retiros y gastos", (t.TotalIngresos - t.TotalRetiros - t.TotalGastos).ToString("C0"));
        Fila("= Debería haber", t.EfectivoEsperado?.ToString("C0") ?? "-", negrita: true);
        Fila("Contado", t.EfectivoContado?.ToString("C0") ?? "-", negrita: true);

        var diferencia = t.Diferencia ?? 0;
        (TextoResultado.Text, var color, var fondo) = diferencia switch
        {
            0 => ("La caja cuadra", Brushes.DarkGreen, "#FFE6F4EA"),
            > 0 => ("Sobra dinero", Brushes.DarkGoldenrod, "#FFFFF8E1"),
            _ => ("Falta dinero", Brushes.Firebrick, "#FFFDECEA"),
        };
        TextoDiferencia.Text = Math.Abs(diferencia).ToString("C0");
        TextoDiferencia.Foreground = color;
        TextoResultado.Foreground = color;
        CuadroDiferencia.BorderBrush = color;
        CuadroDiferencia.Background = (Brush)new BrushConverter().ConvertFromString(fondo)!;

        BotonTerminar.Focus();
    }

    private void Fila(string etiqueta, string valor, bool negrita = false)
    {
        var fila = TablaResumen.RowDefinitions.Count;
        TablaResumen.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var peso = negrita ? FontWeights.SemiBold : FontWeights.Normal;

        var izquierda = new TextBlock { Text = etiqueta, FontWeight = peso, Margin = new Thickness(0, 2, 16, 2) };
        var derecha = new TextBlock { Text = valor, FontWeight = peso, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 2) };
        Grid.SetRow(izquierda, fila);
        Grid.SetRow(derecha, fila);
        Grid.SetColumn(derecha, 1);
        TablaResumen.Children.Add(izquierda);
        TablaResumen.Children.Add(derecha);
    }

    private void Terminar_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Error(string mensaje)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        CajaContado.Focus();
        CajaContado.SelectAll();
    }
}
