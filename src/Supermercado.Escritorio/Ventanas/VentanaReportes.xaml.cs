using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Reportes para el dueño (Ctrl+R, solo administrador): ventas y ganancia, productos más vendidos,
/// medios de pago, cajeros, IVA por tarifa y cierres de caja, entre dos fechas. Se pueden exportar a Excel.
/// </summary>
public partial class VentanaReportes : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private ReporteVentasDto? _reporte;
    private IReadOnlyList<CierreResumenDto> _cierres = [];
    private bool _ocupado;

    public VentanaReportes(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("es-CO"); // fechas del calendario en español
    }

    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.Today);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PonerFechas(Hoy, Hoy);
        await VerAsync();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
            return;

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await VerAsync();
        }
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Exportar();
        }
    }

    private async void Ver_Click(object sender, RoutedEventArgs e) => await VerAsync();

    private void Exportar_Click(object sender, RoutedEventArgs e) => Exportar();

    private async void Rapido_Click(object sender, RoutedEventArgs e)
    {
        var hoy = Hoy;
        var inicioMes = new DateOnly(hoy.Year, hoy.Month, 1);
        var (desde, hasta) = ((sender as Button)?.Tag as string) switch
        {
            "ayer" => (hoy.AddDays(-1), hoy.AddDays(-1)),
            "7dias" => (hoy.AddDays(-6), hoy),
            "mes" => (inicioMes, hoy),
            "mespasado" => (inicioMes.AddMonths(-1), inicioMes.AddDays(-1)),
            "anio" => (new DateOnly(hoy.Year, 1, 1), hoy),
            _ => (hoy, hoy),
        };
        PonerFechas(desde, hasta);
        await VerAsync();
    }

    private void PonerFechas(DateOnly desde, DateOnly hasta)
    {
        FechaDesde.SelectedDate = desde.ToDateTime(TimeOnly.MinValue);
        FechaHasta.SelectedDate = hasta.ToDateTime(TimeOnly.MinValue);
    }

    // ───────────────────────────── Cargar ─────────────────────────────

    private async Task VerAsync()
    {
        if (FechaDesde.SelectedDate is not { } d || FechaHasta.SelectedDate is not { } h)
        {
            MostrarError("Escoja las dos fechas.");
            return;
        }
        var desde = DateOnly.FromDateTime(d);
        var hasta = DateOnly.FromDateTime(h);
        if (RangoReporte.Revisar(desde, hasta) is { } error)
        {
            MostrarError(error);
            return;
        }

        _ocupado = true;
        MostrarInfo("Calculando...");
        try
        {
            _reporte = await _api.ReporteVentasAsync(desde, hasta);
            _cierres = await _api.ReporteCierresAsync(desde, hasta);
            Mostrar(_reporte, _cierres);
            MostrarInfo(desde == hasta
                ? $"Reporte del {desde.ToString("dddd d 'de' MMMM 'de' yyyy", Colombia)}."
                : $"Reporte del {desde.ToString("d 'de' MMMM 'de' yyyy", Colombia)} al {hasta.ToString("d 'de' MMMM 'de' yyyy", Colombia)}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo traer el reporte: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    private void Mostrar(ReporteVentasDto r, IReadOnlyList<CierreResumenDto> cierres)
    {
        PanelDatos.Children.Clear();
        Dato("Total vendido", Pesos(r.TotalVentas), destacado: true);
        Dato("Ventas", r.CantidadVentas.ToString("N0", Colombia));
        Dato("Ticket promedio", Pesos(r.TicketPromedio));
        Dato("Ganancia", Pesos(r.Ganancia), destacado: true);
        Dato("Margen", r.MargenPorcentaje.ToString("0.#", Colombia) + " %");
        Dato("Costo de lo vendido", Pesos(r.CostoTotal));
        Dato("Subtotal sin IVA", Pesos(r.Subtotal));
        Dato("IVA", Pesos(r.TotalIva));
        if (r.TotalDescuentos > 0)
            Dato($"Descuentos dados ({r.VentasConDescuento} ventas)", Pesos(r.TotalDescuentos));
        if (r.CantidadAnuladas > 0)
            Dato($"Anuladas ({r.CantidadAnuladas}, no suman)", Pesos(r.TotalAnulado));

        TablaDias.ItemsSource = r.PorDia.Select(x => new
        {
            Dia = x.Dia.ToString("ddd dd/MM/yyyy", Colombia),
            Ventas = x.CantidadVentas.ToString("N0", Colombia),
            Total = Pesos(x.Total),
            Ganancia = Pesos(x.Ganancia),
        }).ToList();

        TablaProductos.ItemsSource = r.Productos.Select((p, i) => new
        {
            Puesto = i + 1,
            Codigo = p.CodigoBarras,
            p.Nombre,
            Cantidad = p.Cantidad.ToString("0.###", Colombia),
            CantidadNumero = p.Cantidad,
            Total = Pesos(p.Total),
            TotalNumero = p.Total,
            Ganancia = Pesos(p.Ganancia),
            GananciaNumero = p.Ganancia,
            Margen = p.Total == 0 ? "" : (p.Ganancia * 100 / p.Total).ToString("0.#", Colombia) + " %",
            MargenNumero = p.Total == 0 ? 0 : p.Ganancia / p.Total,
        }).ToList();

        TablaMedios.ItemsSource = r.PorMetodoPago.Select(m => new
        {
            Nombre = m.MetodoPago.Nombre(),
            Ventas = m.CantidadVentas.ToString("N0", Colombia),
            Total = Pesos(m.Total),
        }).ToList();

        TablaCajeros.ItemsSource = r.PorCajero.Select(c => new
        {
            Nombre = c.Cajero,
            Ventas = c.CantidadVentas.ToString("N0", Colombia),
            Total = Pesos(c.Total),
        }).ToList();

        TablaIva.ItemsSource = r.PorIva.Select(i => new
        {
            Tarifa = i.Porcentaje == 0 ? "0 % (excluido / exento)" : i.Porcentaje.ToString("0.##", Colombia) + " %",
            Base = Pesos(i.Base),
            Iva = Pesos(i.Iva),
            Total = Pesos(i.Total),
        }).ToList();

        TablaCierres.ItemsSource = cierres.Select(c => new
        {
            Turno = "#" + c.TurnoId,
            Caja = c.NumeroCaja,
            c.Cajero,
            Cerro = c.CerradoEl.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia),
            Ventas = c.CantidadVentas.ToString("N0", Colombia),
            Total = Pesos(c.TotalVentas),
            Esperado = Pesos(c.EfectivoEsperado),
            Contado = Pesos(c.EfectivoContado),
            Diferencia = c.Diferencia == 0 ? "Cuadra" : (c.Diferencia > 0 ? "+" : "") + Pesos(c.Diferencia),
            c.Observaciones,
        }).ToList();
    }

    private void Dato(string titulo, string valor, bool destacado = false)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = titulo, Foreground = Brushes.DimGray, FontSize = 14 });
        panel.Children.Add(new TextBlock
        {
            Text = valor,
            FontSize = destacado ? 26 : 20,
            FontWeight = destacado ? FontWeights.Bold : FontWeights.SemiBold,
        });
        PanelDatos.Children.Add(new Border { Style = (Style)FindResource("Dato"), Child = panel });
    }

    // ───────────────────────────── Exportar ─────────────────────────────

    /// <summary>
    /// Guarda el reporte como .csv separado por punto y coma: el Excel en español lo abre directo,
    /// con cada dato en su columna y los números listos para sumar.
    /// </summary>
    private void Exportar()
    {
        if (_reporte is not { } r)
        {
            MostrarError("Primero genere un reporte (Enter).");
            return;
        }

        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar reporte a Excel",
            FileName = r.Desde == r.Hasta ? $"Reporte {r.Desde:yyyy-MM-dd}" : $"Reporte {r.Desde:yyyy-MM-dd} a {r.Hasta:yyyy-MM-dd}",
            DefaultExt = ".csv",
            Filter = "Archivo para Excel (*.csv)|*.csv",
        };
        if (dialogo.ShowDialog(this) != true)
            return;

        try
        {
            File.WriteAllText(dialogo.FileName, ExportarCsv.Reporte(r, _cierres), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MostrarInfo("Reporte exportado: " + dialogo.FileName);
            if (MessageBox.Show(this, "¿Abrir el archivo ahora?", "Exportar", MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialogo.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MostrarError("No se pudo guardar el archivo: " + ex.Message + " (¿Lo tiene abierto en Excel?)");
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Brushes.Black;
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoEstado.Foreground = Brushes.Firebrick;
        TextoEstado.Text = mensaje;
    }
}
