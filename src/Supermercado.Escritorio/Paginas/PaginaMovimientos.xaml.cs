using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Turnos;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Retiros, gastos e ingresos de dinero en el turno (F9). Cada uno lo autoriza un administrador, abre el cajón,
/// puede imprimir un comprobante para firmar y entra en el cuadre del cierre de caja.
/// </summary>
public partial class PaginaMovimientos : UserControl, IPagina
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly TurnoDto _turno;
    private readonly ServicioImpresion _impresion;
    private readonly Func<string, Func<ClienteApi, Task>, Task<bool>> _conAdministrador;
    private bool _ocupado;

    public PaginaMovimientos(ClienteApi api, TurnoDto turno, ServicioImpresion impresion, bool esAdministrador,
        Func<string, Func<ClienteApi, Task>, Task<bool>> conAdministrador)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaValor);
        _api = api;
        _turno = turno;
        _impresion = impresion;
        _conAdministrador = conAdministrador;
        TextoSubtitulo.Text = $"Turno #{turno.Id} · Caja {turno.NumeroCaja} · {turno.Cajero} · movimientos de efectivo que no son ventas";
        TextoAutorizacion.Text = esAdministrador
            ? "🔓 Queda registrado con su usuario."
            : "🔒 Para guardar se necesita autorización de un administrador.";
        ActualizarTipo();
        Loaded += async (_, _) => await CargarAsync();
    }

    private TipoMovimientoCaja TipoActual =>
        OpcionGasto.IsChecked == true ? TipoMovimientoCaja.Gasto
        : OpcionIngreso.IsChecked == true ? TipoMovimientoCaja.Ingreso
        : TipoMovimientoCaja.Retiro;

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        switch (e.Key)
        {
            case Key.F2: OpcionRetiro.IsChecked = true; Enfocar(); return true;
            case Key.F3: OpcionGasto.IsChecked = true; Enfocar(); return true;
            case Key.F4: OpcionIngreso.IsChecked = true; Enfocar(); return true;
            case Key.F5: Lanzar(ReimprimirAsync); return true;

            // Enter en el valor pasa al concepto; en el concepto, guarda.
            case Key.Enter when CajaValor.IsKeyboardFocusWithin:
                CajaConcepto.Focus();
                CajaConcepto.SelectAll();
                return true;
            case Key.Enter:
                Lanzar(GuardarAsync);
                return true;

            case Key.Up or Key.Down when ListaMovimientos.Items.Count > 0:
                ListaMovimientos.SelectedIndex = Math.Clamp(ListaMovimientos.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0,
                    ListaMovimientos.Items.Count - 1);
                ListaMovimientos.ScrollIntoView(ListaMovimientos.SelectedItem);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Hace la tarea larga de una tecla después de marcarla como usada (los errores llegan al aviso general).</summary>
    private static async void Lanzar(Func<Task> tarea) => await tarea();

    public bool PuedeSalir() => !_ocupado;

    public void AlSalir()
    {
    }

    public void Enfocar()
    {
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    // ───────────────────────────── Botones ─────────────────────────────

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

    private async void Reimprimir_Click(object sender, RoutedEventArgs e) => await ReimprimirAsync();

    private void Tipo_Checked(object sender, RoutedEventArgs e) => ActualizarTipo();

    /// <summary>El texto de ayuda y el botón dicen qué tipo de movimiento se va a guardar.</summary>
    private void ActualizarTipo()
    {
        if (AyudaTipo is null || TextoBotonGuardar is null)
            return; // todavía se está construyendo la página

        var (texto, efecto) = TipoActual switch
        {
            TipoMovimientoCaja.Gasto => (" Pago hecho con dinero de la caja. Ejemplo: pago a Postobón factura 123.", "Resta del efectivo esperado."),
            TipoMovimientoCaja.Ingreso => (" Dinero que se mete a la caja. Ejemplo: sencillo para dar cambio.", "Suma al efectivo esperado."),
            _ => (" Dinero que se saca para guardar. Ejemplo: retiro parcial a caja fuerte.", "Resta del efectivo esperado."),
        };
        AyudaTipo.Text = TipoActual.Nombre() + ":";
        AyudaTexto.Text = texto;
        AyudaEfecto.Text = efecto;
        TextoBotonGuardar.Text = "Guardar " + TipoActual.Nombre().ToLowerInvariant();
    }

    // ───────────────────────────── Datos ─────────────────────────────

    private async Task CargarAsync(long? seleccionar = null)
    {
        try
        {
            var movimientos = (await _api.MovimientosCajaAsync(_turno.Id)).OrderBy(m => m.FechaHora).ToList();
            var filas = movimientos.Select((m, i) => new FilaMovimiento(m, i + 1)).ToList();
            ListaMovimientos.ItemsSource = filas;
            ListaMovimientos.SelectedItem = filas.FirstOrDefault(f => f.Movimiento.Id == seleccionar) ?? filas.LastOrDefault();
            if (ListaMovimientos.SelectedItem is { } fila)
                ListaMovimientos.ScrollIntoView(fila);
            TextoListaVacia.Visibility = filas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var neto = movimientos.Sum(m => m.Tipo.Signo() * m.Valor);
            string Contar(TipoMovimientoCaja t, string uno, string varios) =>
                movimientos.Count(m => m.Tipo == t) is var n && n == 1 ? $"1 {uno}" : $"{n} {varios}";
            TextoResumen.Text = movimientos.Count == 0 ? "Sin movimientos"
                : $"{Contar(TipoMovimientoCaja.Retiro, "retiro", "retiros")} · {Contar(TipoMovimientoCaja.Gasto, "gasto", "gastos")} · " +
                  $"{Contar(TipoMovimientoCaja.Ingreso, "ingreso", "ingresos")} · efecto en el efectivo de la caja:";
            TextoNeto.Text = movimientos.Count == 0 ? "" : (neto >= 0 ? "+" : "-") + Pesos(Math.Abs(neto));
            TextoNeto.Foreground = (Brush)FindResource(neto >= 0 ? "Exito" : "Texto");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar los movimientos: " + ex.Message);
        }
    }

    private async Task GuardarAsync()
    {
        if (_ocupado)
            return;

        if (!Numeros.IntentarLeerPrecio(CajaValor.Text, out var valor) || valor <= 0)
        {
            MostrarError("Escriba el valor, por ejemplo 50000 o 50.000.");
            Enfocar();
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

        var ventana = Window.GetWindow(this)!;
        var tipo = datos.Tipo.Nombre().ToLowerInvariant();
        if (MessageBox.Show(ventana, $"¿Registrar {tipo} de {Pesos(valor)}?\nConcepto: {datos.Concepto.Trim()}",
                "Movimiento de caja", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        MovimientoCajaDto? guardado = null;
        try
        {
            var autorizado = await _conAdministrador($"Registrar {tipo} de caja por {Pesos(valor)}.",
                async api => guardado = await api.RegistrarMovimientoCajaAsync(_turno.Id, datos));
            if (!autorizado || guardado is null)
                return;

            CajaValor.Clear();
            CajaConcepto.Clear();
            await CargarAsync(guardado.Id);
            MostrarInfo($"Se registró el {tipo} por {Pesos(guardado.Valor)} (comprobante #{guardado.Id}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo registrar: " + ex.Message);
            return;
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
            Enfocar();
        }

        // Abre el cajón y, si quieren, imprime el comprobante para firmar.
        if (!_impresion.Configuracion.HayImpresora)
            return;
        var imprimir = MessageBox.Show(ventana, "¿Imprimir el comprobante para firmar?", "Movimiento de caja",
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
        if ((ListaMovimientos.SelectedItem as FilaMovimiento)?.Movimiento is not { } seleccionado)
        {
            MostrarError("Todavía no hay movimientos para reimprimir.");
            return;
        }
        if (!_impresion.Configuracion.HayImpresora)
        {
            MostrarError("Esta caja no tiene impresora. Un administrador la configura en Ajustes (F10).");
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

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);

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

    public sealed record FilaMovimiento(MovimientoCajaDto Movimiento, int Posicion)
    {
        public string Numero => Posicion.ToString(Colombia);
        public string Comprobante => $"Comprobante #{Movimiento.Id}";
        public string Hora => Movimiento.FechaHora.ToLocalTime().ToString("h:mm tt", Colombia);
        public string Tipo => Movimiento.Tipo.Nombre();
        public string Valor => (Movimiento.Tipo.Signo() > 0 ? "+" : "-") + Movimiento.Valor.ToString("C0", Colombia);
        public string Concepto => Movimiento.Concepto;
        public string Autorizo => Movimiento.RegistradoPor;
    }
}
