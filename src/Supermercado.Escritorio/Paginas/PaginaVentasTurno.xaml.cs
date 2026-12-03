using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClosedXML.Excel;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Ventanas;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Ventas del turno abierto (F11): totales por medio de pago, la lista de ventas y el tiquete de la escogida.
/// Desde aquí se reimprime cualquiera (F5) o se anula (Supr, con autorización de un administrador). Una venta
/// anulada no cuenta en el cierre de caja y sus productos vuelven al inventario.
/// </summary>
public partial class PaginaVentasTurno : UserControl, IPagina
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly TurnoDto _turno;
    private readonly ServicioImpresion _impresion;
    private readonly Func<string, Func<ClienteApi, Task>, Task<bool>> _conAdministrador;
    private List<FilaVenta> _filas = [];
    private VentaDto? _detalle;
    private bool _ocupado;
    private int _consulta;

    /// <param name="conAdministrador">
    /// Ejecuta una acción con la sesión de un administrador (si quien está en la caja es cajero, pide
    /// usuario y contraseña de un administrador). Devuelve false si no se autorizó.
    /// </param>
    public PaginaVentasTurno(ClienteApi api, TurnoDto turno, ServicioImpresion impresion,
        Func<string, Func<ClienteApi, Task>, Task<bool>> conAdministrador)
    {
        InitializeComponent();
        _api = api;
        _turno = turno;
        _impresion = impresion;
        _conAdministrador = conAdministrador;

        var abierto = turno.AbiertoEl.ToLocalTime();
        var cuando = abierto.Date == DateTime.Today ? "hoy" : "el " + abierto.ToString("dd/MM/yyyy", Colombia);
        TextoSubtitulo.Text = $"Turno #{turno.Id} · Caja {turno.NumeroCaja} · {turno.Cajero} · abierto {cuando} a las " +
                              abierto.ToString("h:mm tt", Colombia);
        Loaded += async (_, _) => await CargarAsync(null);
    }

    /// <summary>Se llama cada vez que se anula una venta (la caja actualiza la última venta para F5).</summary>
    public event Action<VentaDto>? VentaAnulada;

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        switch (e.Key)
        {
            case Key.Escape when PanelBuscar.Visibility == Visibility.Visible:
                CerrarBusqueda();
                return true;
            case Key.B when Keyboard.Modifiers == ModifierKeys.Control:
                AbrirBusqueda();
                return true;
            case Key.F5:
                Lanzar(ReimprimirAsync);
                return true;
            case Key.Delete when !CajaBuscar.IsKeyboardFocusWithin:
                Lanzar(AnularAsync);
                return true;
            case Key.Up or Key.Down:
                MoverSeleccion(e.Key == Key.Down ? 1 : -1);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Hace la tarea larga de una tecla después de marcarla como usada (los errores llegan al aviso general).</summary>
    private static async void Lanzar(Func<Task> tarea) => await tarea();

    public bool PuedeSalir() => !_ocupado;

    public void AlSalir() => _consulta++; // descarta respuestas que lleguen tarde

    public void Enfocar()
    {
        if (PanelBuscar.Visibility == Visibility.Visible)
            CajaBuscar.Focus();
        else
            Focus();
    }

    // ───────────────────────────── Botones ─────────────────────────────

    private async void Reimprimir_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await ReimprimirAsync();
    }

    private async void Anular_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await AnularAsync();
    }

    private void Buscar_Click(object sender, RoutedEventArgs e)
    {
        if (PanelBuscar.Visibility == Visibility.Visible)
            CerrarBusqueda();
        else
            AbrirBusqueda();
    }

    private void Exportar_Click(object sender, RoutedEventArgs e) => Exportar();

    private async void ListaVentas_SelectionChanged(object sender, SelectionChangedEventArgs e) => await MostrarDetalleAsync();

    private void CajaBuscar_TextChanged(object sender, TextChangedEventArgs e) => Filtrar();

    private void MoverSeleccion(int paso)
    {
        if (ListaVentas.Items.Count == 0)
            return;
        ListaVentas.SelectedIndex = Math.Clamp(ListaVentas.SelectedIndex + paso, 0, ListaVentas.Items.Count - 1);
        ListaVentas.ScrollIntoView(ListaVentas.SelectedItem);
    }

    // ───────────────────────────── Buscar ─────────────────────────────

    private void AbrirBusqueda()
    {
        PanelBuscar.Visibility = Visibility.Visible;
        CajaBuscar.Focus();
        CajaBuscar.SelectAll();
    }

    private void CerrarBusqueda()
    {
        CajaBuscar.Text = "";
        PanelBuscar.Visibility = Visibility.Collapsed;
        Focus();
    }

    /// <summary>Muestra solo las ventas cuyo número, hora, medio o valor contienen lo escrito.</summary>
    private void Filtrar()
    {
        var texto = CajaBuscar.Text.Trim().TrimStart('#').Replace("$", "").Replace(".", "").Trim();
        var seleccion = (ListaVentas.SelectedItem as FilaVenta)?.Venta.Id;
        var visibles = texto.Length == 0
            ? _filas
            : _filas.Where(f => f.Venta.Id.ToString(Colombia).Contains(texto, StringComparison.OrdinalIgnoreCase)
                                || f.Hora.Contains(texto, StringComparison.OrdinalIgnoreCase)
                                || f.Pago.Contains(texto, StringComparison.OrdinalIgnoreCase)
                                || f.Venta.Total.ToString("0", Colombia).Contains(texto, StringComparison.OrdinalIgnoreCase))
                .ToList();
        ListaVentas.ItemsSource = visibles;
        TextoListaVacia.Text = _filas.Count == 0 ? "Todavía no hay ventas en este turno." : "Ninguna venta coincide con la búsqueda.";
        TextoListaVacia.Visibility = visibles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var fila = visibles.FirstOrDefault(f => f.Venta.Id == seleccion) ?? visibles.FirstOrDefault();
        ListaVentas.SelectedItem = fila;
        if (fila is not null)
            ListaVentas.ScrollIntoView(fila);
    }

    // ───────────────────────────── Datos ─────────────────────────────

    private async Task CargarAsync(long? seleccionar)
    {
        try
        {
            var ventas = await _api.VentasDelTurnoAsync(_turno.Id);
            _filas = ventas.Select(v => new FilaVenta(v)).ToList();
            MostrarTotales(ventas);

            if (seleccionar is not null)
                ListaVentas.SelectedItem = null;
            Filtrar();
            if (seleccionar is not null && _filas.FirstOrDefault(f => f.Venta.Id == seleccionar) is { } elegida
                && ListaVentas.Items.Contains(elegida))
            {
                ListaVentas.SelectedItem = elegida;
                ListaVentas.ScrollIntoView(elegida);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar las ventas: " + ex.Message);
        }
    }

    /// <summary>Las tarjetas de arriba: total vendido y cuánto entró por cada medio (sin las anuladas).</summary>
    private void MostrarTotales(IReadOnlyList<VentaResumenDto> ventas)
    {
        var vigentes = ventas.Where(v => !v.Anulada).ToList();
        var anuladas = ventas.Count - vigentes.Count;
        TextoTotalVendido.Text = Pesos(vigentes.Sum(v => v.Total));
        TextoCantidadVendida.Text = Cantidad(vigentes.Count, "venta pagada", "ventas pagadas") +
                                    (anuladas > 0 ? $" · {Cantidad(anuladas, "anulada", "anuladas")}" : "");

        void Tarjeta(TextBlock valor, TextBlock detalle, Func<MetodoPago, bool> cuales)
        {
            // Cada pago suma en su medio: una venta mixta pone su parte en efectivo en Efectivo y la de Nequi en "otros".
            // (Si el servidor no manda los pagos, se usa el medio de la venta completa, como antes.)
            IEnumerable<PagoDto> PagosDe(VentaResumenDto v) => v.Pagos ?? [new PagoDto(v.MetodoPago, v.Total)];
            var delMedio = ventas.Where(v => PagosDe(v).Any(p => cuales(p.MetodoPago))).ToList();
            var pagadas = delMedio.Where(v => !v.Anulada).ToList();
            var anuladasMedio = delMedio.Count - pagadas.Count;
            valor.Text = Pesos(pagadas.Sum(v => PagosDe(v).Where(p => cuales(p.MetodoPago)).Sum(p => p.Valor)));
            detalle.Text = Cantidad(pagadas.Count, "venta", "ventas") +
                           (anuladasMedio > 0 ? $" · {Cantidad(anuladasMedio, "anulada", "anuladas")}" : "");
        }

        Tarjeta(TextoEfectivo, TextoEfectivoDetalle, m => m == MetodoPago.Efectivo);
        Tarjeta(TextoTarjeta, TextoTarjetaDetalle, m => m == MetodoPago.Tarjeta);
        Tarjeta(TextoOtros, TextoOtrosDetalle, m => m is not (MetodoPago.Efectivo or MetodoPago.Tarjeta));
    }

    /// <summary>Trae del servidor los productos y pagos de la venta escogida y arma el tiquete.</summary>
    private async Task MostrarDetalleAsync()
    {
        var consulta = ++_consulta; // si se mueve rápido con las flechas, solo cuenta la última
        _detalle = null;
        if (ListaVentas.SelectedItem is not FilaVenta fila)
        {
            PanelTiquete.Visibility = Visibility.Collapsed;
            TextoSinTiquete.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            var venta = await _api.ObtenerVentaAsync(fila.Venta.Id);
            if (consulta != _consulta || venta is null)
                return;

            _detalle = venta;
            var fecha = venta.FechaHora.ToLocalTime();
            TextoTiqueteVenta.Text = $"Venta #{venta.Id}";
            TextoTiqueteInfo.Text = $"Caja {venta.NumeroCaja} · {_turno.Cajero} · {fecha.ToString("dd/MM/yyyy · h:mm tt", Colombia)}" +
                                    (venta.Cliente is { } cliente ? $"\nCliente: {cliente.Nombre}" : "");
            PanelAnulada.Visibility = venta.Anulada ? Visibility.Visible : Visibility.Collapsed;
            TextoAnulada.Text = venta.Anulada
                ? $"ANULADA el {venta.AnuladaEl!.Value.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia)}. Motivo: {venta.MotivoAnulacion}"
                : "";
            BotonAnular.IsEnabled = !venta.Anulada;

            ListaLineas.ItemsSource = venta.Lineas.Select(l => new
            {
                l.Nombre,
                Detalle = $"{l.Cantidad:0.###} × {Pesos(l.PrecioUnitario)}" + (l.Descuento > 0 ? $"  − {Pesos(l.Descuento)}" : ""),
                Total = Pesos(l.Total),
            }).ToList();

            var pagos = new List<object>();
            foreach (var pago in venta.Pagos)
            {
                var nombre = pago.MetodoPago == MetodoPago.Efectivo ? "Efectivo recibido" : pago.MetodoPago.Nombre();
                pagos.Add(new { Texto = nombre, Valor = Pesos(pago.Valor) });
            }
            if (venta.TotalDescuento > 0)
                pagos.Add(new { Texto = "Descuentos", Valor = "− " + Pesos(venta.TotalDescuento) });
            if (venta.Cambio > 0)
                pagos.Add(new { Texto = "Cambio", Valor = Pesos(venta.Cambio) });
            ListaPagos.ItemsSource = pagos;
            TextoTiqueteTotal.Text = Pesos(venta.Total);

            PanelTiquete.Visibility = Visibility.Visible;
            TextoSinTiquete.Visibility = Visibility.Collapsed;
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
            MostrarError("Escoja una venta de la lista (con el mouse o las flechas ↑ ↓).");
            return;
        }
        if (!_impresion.Configuracion.HayImpresora)
        {
            MostrarError("Esta caja no tiene impresora. Un administrador la configura en Ajustes (F10).");
            return;
        }

        _ocupado = true;
        try
        {
            await _impresion.ImprimirVentaAsync(venta, _turno.Cajero, abrirCajon: false);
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
            MostrarError("Escoja la venta que quiere anular (con el mouse o las flechas ↑ ↓).");
            return;
        }
        if (venta.Anulada)
        {
            MostrarError($"La venta #{venta.Id} ya está anulada.");
            return;
        }

        var ventana = Window.GetWindow(this);
        var pedir = new VentanaTexto("Anular venta",
            $"¿Por qué se anula la venta #{venta.Id} de {Pesos(venta.Total)}?\n" +
            "(Por ejemplo: el cliente no la llevó, se cobró dos veces, error en los productos.)",
            minimo: 3, maximo: AnularVentaDto.MaximoMotivo) { Owner = ventana };
        if (pedir.ShowDialog() != true)
            return;

        var otrosMedios = venta.Pagos.Where(p => p.MetodoPago != MetodoPago.Efectivo).ToList();
        var aviso = $"Se va a ANULAR la venta #{venta.Id} por {Pesos(venta.Total)}.\n\n" +
                    "• Los productos vuelven al inventario.\n" +
                    "• La venta no contará en el cierre de caja.\n" +
                    "• Devuelva al cliente lo que pagó" +
                    (otrosMedios.Count > 0
                        ? $" (lo pagado con {string.Join(", ", otrosMedios.Select(p => p.MetodoPago.Nombre()))} se devuelve por ese mismo medio)."
                        : " en efectivo.") +
                    "\n\nNo se puede deshacer. ¿Continuar?";
        if (MessageBox.Show(ventana!, aviso, "Anular venta", MessageBoxButton.YesNo, MessageBoxImage.Warning,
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

            VentaAnulada?.Invoke(anulada);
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
            && MessageBox.Show(ventana!, "¿Imprimir el comprobante de la anulación?", "Anular venta", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
        {
            try
            {
                await _impresion.ImprimirVentaAsync(anulada, _turno.Cajero, abrirCajon: false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                MostrarError("La venta quedó anulada, pero no se pudo imprimir: " + ex.Message);
            }
        }
    }

    /// <summary>Guarda la lista de ventas del turno en un archivo de Excel.</summary>
    private void Exportar()
    {
        if (_filas.Count == 0)
        {
            MostrarError("No hay ventas para exportar.");
            return;
        }

        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar ventas del turno",
            FileName = $"Ventas turno {_turno.Id} caja {_turno.NumeroCaja}",
            DefaultExt = ".xlsx",
            Filter = "Libro de Excel (*.xlsx)|*.xlsx",
        };
        if (dialogo.ShowDialog(Window.GetWindow(this)) != true)
            return;

        try
        {
            using var libro = new XLWorkbook();
            var hoja = libro.Worksheets.Add("Ventas");
            string[] titulos = ["Venta", "Fecha", "Hora", "Medio de pago", "Total", "Estado"];
            for (var i = 0; i < titulos.Length; i++)
                hoja.Cell(1, i + 1).Value = titulos[i];
            hoja.Row(1).Style.Font.Bold = true;

            var fila = 2;
            foreach (var f in _filas)
            {
                var fecha = f.Venta.FechaHora.ToLocalTime();
                hoja.Cell(fila, 1).Value = f.Venta.Id;
                hoja.Cell(fila, 2).Value = fecha.ToString("dd/MM/yyyy", Colombia);
                hoja.Cell(fila, 3).Value = fecha.ToString("h:mm tt", Colombia);
                hoja.Cell(fila, 4).Value = f.Pago;
                hoja.Cell(fila, 5).Value = f.Venta.Total;
                hoja.Cell(fila, 5).Style.NumberFormat.Format = "$ #,##0";
                hoja.Cell(fila, 6).Value = f.Estado;
                fila++;
            }
            hoja.Columns().AdjustToContents();
            libro.SaveAs(dialogo.FileName);
            MostrarInfo("Ventas exportadas: " + dialogo.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarError("No se pudo guardar el archivo: " + ex.Message + " (¿Lo tiene abierto en Excel?)");
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);

    private static string Cantidad(int n, string singular, string plural) => n == 1 ? $"1 {singular}" : $"{n} {plural}";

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

    public sealed record FilaVenta(VentaResumenDto Venta)
    {
        public string Numero => "#" + Venta.Id;
        public string Hora => Venta.FechaHora.ToLocalTime().ToString("h:mm tt", Colombia);
        public string Pago => Venta.MetodoPago == MetodoPago.Tarjeta ? "Tarjeta" : Venta.MetodoPago.Nombre();
        public string Total => Venta.Total.ToString("C0", Colombia);
        public bool Anulada => Venta.Anulada;
        public string Estado => Venta.Anulada ? "Anulada" : "Pagada";
    }
}
