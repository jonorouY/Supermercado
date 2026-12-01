using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Turnos;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Retiros, gastos e ingresos de dinero en el turno (tecla F11). Cada uno lo autoriza un administrador,
/// abre el cajón, puede imprimir un comprobante para firmar y entra en el cuadre del cierre.
/// </summary>
public partial class VentanaMovimientosCaja : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly TurnoDto _turno;
    private readonly ServicioImpresion _impresion;
    private readonly Func<string, Func<ClienteApi, Task>, Task<bool>> _conAdministrador;
    private MovimientoCajaDto? _ultimo;
    private bool _ocupado;

    public VentanaMovimientosCaja(ClienteApi api, TurnoDto turno, ServicioImpresion impresion,
        Func<string, Func<ClienteApi, Task>, Task<bool>> conAdministrador)
    {
        InitializeComponent();
        _api = api;
        _turno = turno;
        _impresion = impresion;
        _conAdministrador = conAdministrador;
        TextoTitulo.Text = $"Turno #{turno.Id} · Caja {turno.NumeroCaja} · {turno.Cajero}";
    }

    private TipoMovimientoCaja TipoActual =>
        OpcionGasto.IsChecked == true ? TipoMovimientoCaja.Gasto
        : OpcionIngreso.IsChecked == true ? TipoMovimientoCaja.Ingreso
        : TipoMovimientoCaja.Retiro;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ActualizarAyuda();
        CajaValor.Focus();
        await CargarAsync();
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
                return;
            case Key.F2:
                e.Handled = true;
                OpcionRetiro.IsChecked = true;
                break;
            case Key.F3:
                e.Handled = true;
                OpcionGasto.IsChecked = true;
                break;
            case Key.F4:
                e.Handled = true;
                OpcionIngreso.IsChecked = true;
                break;
            case Key.F5:
                e.Handled = true;
                await ReimprimirAsync();
                return;
            case Key.Enter:
                e.Handled = true;
                await GuardarAsync();
                return;
            default:
                return;
        }

        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private void Opcion_Checked(object sender, RoutedEventArgs e) => ActualizarAyuda();

    private void ActualizarAyuda()
    {
        if (TextoAyuda is null)
            return; // todavía se está construyendo la ventana

        TextoAyuda.Text = TipoActual switch
        {
            TipoMovimientoCaja.Gasto => "Pago hecho con dinero de la caja. Ejemplo: Pago a Postobón factura 123. Resta del efectivo esperado.",
            TipoMovimientoCaja.Ingreso => "Dinero que se mete a la caja. Ejemplo: Sencillo para cambio. Suma al efectivo esperado.",
            _ => "Dinero que se saca para guardar. Ejemplo: Retiro parcial a caja fuerte. Resta del efectivo esperado.",
        };
    }

    // ───────────────────────────── Acciones ─────────────────────────────

    private async Task CargarAsync()
    {
        try
        {
            var movimientos = await _api.MovimientosCajaAsync(_turno.Id);
            TablaMovimientos.ItemsSource = movimientos.Select(m => new FilaMovimiento(m)).ToList();
            _ultimo ??= movimientos.FirstOrDefault();

            if (movimientos.Count > 0)
            {
                var neto = movimientos.Sum(m => m.Tipo.Signo() * m.Valor);
                MostrarInfo($"{movimientos.Count} movimientos en el turno. Efecto en la caja: " +
                            (neto >= 0 ? "+" : "−") + Math.Abs(neto).ToString("C0", Colombia));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar los movimientos: " + ex.Message);
        }
    }

    private async Task GuardarAsync()
    {
        if (!Numeros.IntentarLeerPrecio(CajaValor.Text, out var valor) || valor <= 0)
        {
            MostrarError("Escriba el valor, por ejemplo 50000 o 50.000.");
            CajaValor.Focus();
            CajaValor.SelectAll();
            return;
        }

        var datos = new RegistrarMovimientoCajaDto(TipoActual, valor, CajaConcepto.Text);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            MostrarError(string.Join(" ", errores.Values.SelectMany(v => v)));
            (errores.ContainsKey(nameof(RegistrarMovimientoCajaDto.Concepto)) ? CajaConcepto : CajaValor).Focus();
            return;
        }

        var tipo = datos.Tipo.Nombre().ToLowerInvariant();
        if (MessageBox.Show(this, $"¿Registrar {tipo} de {valor.ToString("C0", Colombia)}?\nConcepto: {datos.Concepto.Trim()}",
                "Movimiento de caja", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        MovimientoCajaDto? guardado = null;
        try
        {
            var autorizado = await _conAdministrador($"Registrar {tipo} de caja por {valor.ToString("C0", Colombia)}.",
                async api => guardado = await api.RegistrarMovimientoCajaAsync(_turno.Id, datos));
            if (!autorizado || guardado is null)
                return;

            _ultimo = guardado;
            CajaValor.Clear();
            CajaConcepto.Clear();
            await CargarAsync();
            MostrarInfo($"Se registró el {tipo} #{guardado.Id} por {guardado.Valor.ToString("C0", Colombia)}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo registrar: " + ex.Message);
            return;
        }
        finally
        {
            _ocupado = false;
            CajaValor.Focus();
        }

        // Abre el cajón y, si quieren, imprime el comprobante para firmar.
        if (!_impresion.Configuracion.HayImpresora)
            return;
        var imprimir = MessageBox.Show(this, "¿Imprimir el comprobante para firmar?", "Movimiento de caja",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;
        try
        {
            await _impresion.ImprimirMovimientoCajaAsync(guardado, _turno.NumeroCaja, _turno.Cajero, imprimir);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("El movimiento quedó guardado, pero no se pudo imprimir: " + ex.Message);
        }
    }

    private async Task ReimprimirAsync()
    {
        var seleccionado = (TablaMovimientos.SelectedItem as FilaMovimiento)?.Movimiento ?? _ultimo;
        if (seleccionado is null)
        {
            MostrarError("Todavía no hay movimientos para reimprimir.");
            return;
        }
        if (!_impresion.Configuracion.HayImpresora)
        {
            MostrarError("Esta caja no tiene impresora. Un administrador la configura con F10.");
            return;
        }

        try
        {
            await _impresion.ImprimirMovimientoCajaAsync(seleccionado, _turno.NumeroCaja, _turno.Cajero, imprimir: true);
            MostrarInfo($"Se reimprimió el comprobante #{seleccionado.Id}.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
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

    public sealed record FilaMovimiento(MovimientoCajaDto Movimiento)
    {
        public string Numero => "#" + Movimiento.Id;
        public string Hora => Movimiento.FechaHora.ToLocalTime().ToString("h:mm tt", Colombia);
        public string Tipo => Movimiento.Tipo.Nombre();
        public string Valor => (Movimiento.Tipo.Signo() > 0 ? "+" : "−") + Movimiento.Valor.ToString("C0", Colombia);
        public string Concepto => Movimiento.Concepto;
        public string Autorizo => Movimiento.RegistradoPor;
    }
}
