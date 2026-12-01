using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Ventas del turno abierto (tecla F2): ver el detalle, reimprimir el tiquete de cualquiera y anular
/// una venta (con autorización de un administrador). Una venta anulada no cuenta en el cierre de caja
/// y sus productos vuelven al inventario.
/// </summary>
public partial class VentanaVentasTurno : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly TurnoDto _turno;
    private readonly ServicioImpresion _impresion;
    private readonly string _cajero;
    private readonly Func<string, Func<ClienteApi, Task>, Task<bool>> _conAdministrador;
    private VentaDto? _detalle;
    private bool _ocupado;
    private int _consulta;

    /// <param name="conAdministrador">
    /// Ejecuta una acción con la sesión de un administrador (si quien está en la caja es cajero, pide
    /// usuario y contraseña de un administrador). Devuelve false si no se autorizó.
    /// </param>
    public VentanaVentasTurno(ClienteApi api, TurnoDto turno, ServicioImpresion impresion, string cajero,
        Func<string, Func<ClienteApi, Task>, Task<bool>> conAdministrador)
    {
        InitializeComponent();
        _api = api;
        _turno = turno;
        _impresion = impresion;
        _cajero = cajero;
        _conAdministrador = conAdministrador;
        TextoTitulo.Text = $"Ventas del turno #{turno.Id} · Caja {turno.NumeroCaja} · {turno.Cajero}";
    }

    /// <summary>Ventas que se anularon mientras la ventana estuvo abierta.</summary>
    public List<VentaDto> Anuladas { get; } = [];

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await CargarAsync(null);
        TablaVentas.Focus();
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.F5:
                e.Handled = true;
                await ReimprimirAsync();
                break;
            case Key.Delete:
                e.Handled = true;
                await AnularAsync();
                break;
        }
    }

    private async void TablaVentas_SelectionChanged(object sender, SelectionChangedEventArgs e) => await MostrarDetalleAsync();

    // ───────────────────────────── Datos ─────────────────────────────

    private FilaVenta? Seleccionada => TablaVentas.SelectedItem as FilaVenta;

    private async Task CargarAsync(long? seleccionar)
    {
        try
        {
            var ventas = await _api.VentasDelTurnoAsync(_turno.Id);
            var filas = ventas.Select(v => new FilaVenta(v)).ToList();
            TablaVentas.ItemsSource = filas;

            var vigentes = ventas.Where(v => !v.Anulada).ToList();
            MostrarInfo(ventas.Count == 0
                ? "Todavía no hay ventas en este turno."
                : $"{vigentes.Count} ventas por {vigentes.Sum(v => v.Total).ToString("C0", Colombia)}" +
                  (vigentes.Count < ventas.Count ? $" · {ventas.Count - vigentes.Count} anuladas" : ""));

            var fila = filas.FirstOrDefault(f => f.Venta.Id == seleccionar) ?? filas.FirstOrDefault();
            if (fila is not null)
            {
                TablaVentas.SelectedItem = fila;
                TablaVentas.ScrollIntoView(fila);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar las ventas: " + ex.Message);
        }
    }

    /// <summary>Trae del servidor los productos de la venta escogida.</summary>
    private async Task MostrarDetalleAsync()
    {
        var consulta = ++_consulta; // si se mueve rápido con las flechas, solo cuenta la última
        _detalle = null;
        if (Seleccionada is not { } fila)
        {
            TextoDetalle.Text = "";
            TextoAnulada.Text = "";
            TablaLineas.ItemsSource = null;
            return;
        }

        try
        {
            var venta = await _api.ObtenerVentaAsync(fila.Venta.Id);
            if (consulta != _consulta || venta is null)
                return;

            _detalle = venta;
            var pagos = string.Join(" + ", venta.Pagos.Select(p => $"{p.MetodoPago.Nombre()} {p.Valor.ToString("C0", Colombia)}"));
            TextoDetalle.Text = $"Venta #{venta.Id} · {venta.Total.ToString("C0", Colombia)} · {pagos}" +
                                (venta.Cambio > 0 ? $" · Cambio {venta.Cambio.ToString("C0", Colombia)}" : "");
            TextoAnulada.Text = venta.Anulada
                ? $"ANULADA el {venta.AnuladaEl!.Value.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia)}. Motivo: {venta.MotivoAnulacion}"
                : "";
            TablaLineas.ItemsSource = venta.Lineas;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (consulta == _consulta)
                MostrarError("No se pudo traer el detalle: " + ex.Message);
        }
    }

    // ───────────────────────────── Acciones ─────────────────────────────

    private async Task ReimprimirAsync()
    {
        if (_detalle is not { } venta)
        {
            MostrarError("Escoja una venta con las flechas ↑ ↓.");
            return;
        }
        if (!_impresion.Configuracion.HayImpresora)
        {
            MostrarError("Esta caja no tiene impresora. Un administrador la configura con F10.");
            return;
        }

        _ocupado = true;
        try
        {
            await _impresion.ImprimirVentaAsync(venta, _cajero, abrirCajon: false);
            MostrarInfo($"Se reimprimió la venta #{venta.Id}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    private async Task AnularAsync()
    {
        if (_detalle is not { } venta)
        {
            MostrarError("Escoja la venta que quiere anular con las flechas ↑ ↓.");
            return;
        }
        if (venta.Anulada)
        {
            MostrarError($"La venta #{venta.Id} ya está anulada.");
            return;
        }

        var pedir = new VentanaTexto("Anular venta",
            $"¿Por qué se anula la venta #{venta.Id} de {venta.Total.ToString("C0", Colombia)}?\n" +
            "(Por ejemplo: el cliente no la llevó, se cobró dos veces, error en los productos.)",
            minimo: 3, maximo: AnularVentaDto.MaximoMotivo) { Owner = this };
        if (pedir.ShowDialog() != true)
            return;

        var otrosMedios = venta.Pagos.Where(p => p.MetodoPago != MetodoPago.Efectivo).ToList();
        var aviso = $"Se va a ANULAR la venta #{venta.Id} por {venta.Total.ToString("C0", Colombia)}.\n\n" +
                    "• Los productos vuelven al inventario.\n" +
                    "• La venta no contará en el cierre de caja.\n" +
                    "• Devuelva al cliente lo que pagó" +
                    (otrosMedios.Count > 0
                        ? $" (lo pagado con {string.Join(", ", otrosMedios.Select(p => p.MetodoPago.Nombre()))} se devuelve por ese mismo medio)."
                        : " en efectivo.") +
                    "\n\nNo se puede deshacer. ¿Continuar?";
        if (MessageBox.Show(this, aviso, "Anular venta", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        VentaDto? anulada = null;
        try
        {
            var autorizado = await _conAdministrador($"Anular la venta #{venta.Id}.",
                async api => anulada = await api.AnularVentaAsync(venta.Id, pedir.Texto));
            if (!autorizado || anulada is null)
                return;

            Anuladas.Add(anulada);
            await CargarAsync(anulada.Id);
            MostrarInfo($"Se anuló la venta #{anulada.Id}. Los productos volvieron al inventario.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo anular: " + ex.Message);
            return;
        }
        finally
        {
            _ocupado = false;
        }

        // Comprobante de la anulación (el tiquete de la venta con la marca ANULADA).
        if (_impresion.Configuracion.HayImpresora
            && MessageBox.Show(this, "¿Imprimir el comprobante de la anulación?", "Anular venta", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
        {
            try
            {
                await _impresion.ImprimirVentaAsync(anulada, _cajero, abrirCajon: false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                MostrarError("La venta quedó anulada, pero no se pudo imprimir: " + ex.Message);
            }
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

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

    public sealed record FilaVenta(VentaResumenDto Venta)
    {
        public string Numero => "#" + Venta.Id;
        public string Hora => Venta.FechaHora.ToLocalTime().ToString("h:mm tt", Colombia);
        public string Pago => Venta.MetodoPago.Nombre();
        public string Total => Venta.Total.ToString("C0", Colombia);
        public bool Anulada => Venta.Anulada;
        public string Estado => Venta.Anulada ? "Anulada" : "";
    }
}
