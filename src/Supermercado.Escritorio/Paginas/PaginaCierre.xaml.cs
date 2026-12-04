using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Turnos;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Cierre de caja en dos pasos. Paso 1: el cajero cuenta el efectivo sin ver cuánto debería haber (así el
/// conteo es honesto). Paso 2: con el turno ya cerrado, se ve si la caja cuadró,
/// sobra o falta, la tirilla tal como sale impresa y una observación opcional.
/// </summary>
public partial class PaginaCierre : UserControl, IPagina
{
    private readonly ClienteApi _api;
    private readonly ServicioImpresion _impresion;
    private readonly TurnoDto _turno;

    private TurnoDto? _cerrado;            // null mientras se cuenta (paso 1)
    private DatosNegocioDto _negocio = DatosNegocioDto.Vacio;
    private bool _ocupado;
    private bool _terminado;

    public PaginaCierre(ClienteApi api, ServicioImpresion impresion, TurnoDto turno)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaContado);
        _api = api;
        _impresion = impresion;
        _turno = turno;

        TextoSubtitulo.Text = $"Caja {turno.NumeroCaja} · {turno.Cajero} · Abierto el {turno.AbiertoEl.ToLocalTime():dd/MM/yyyy h:mm tt}" +
                              $" · Base inicial {turno.BaseInicial:C0}";
    }

    /// <summary>El turno quedó cerrado y la persona terminó (ya vio el resultado, escribió la observación, imprimió).</summary>
    public event Action<TurnoDto>? Terminado;

    /// <summary>Volver a la venta sin cerrar el turno (solo en el paso 1).</summary>
    public event Action? Volver;

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        if (_cerrado is null)
        {
            // Paso 1: Enter cierra el turno.
            if (e.Key == Key.Enter)
            {
                Lanzar(CerrarAsync);
                return true;
            }
            return false; // Esc: la ventana vuelve a la venta (PuedeSalir lo permite en el paso 1)
        }

        // Paso 2: el turno ya está cerrado; no se vuelve a la venta, se termina.
        switch (e.Key)
        {
            case Key.Enter:
                Lanzar(TerminarAsync);
                return true;
            case Key.F5:
                Lanzar(ImprimirAsync);
                return true;
            case Key.Escape:
                MostrarInfo("El turno ya quedó cerrado. Presione Enter para terminar.");
                return true;
        }
        return false;
    }

    public bool PuedeSalir()
    {
        if (_ocupado)
            return false;
        if (_cerrado is not null && !_terminado)
        {
            MostrarInfo("El turno ya quedó cerrado. Presione Enter (Terminar) para salir.");
            return false;
        }
        return true;
    }

    public void AlSalir()
    {
    }

    public void Enfocar()
    {
        if (_cerrado is null)
        {
            CajaContado.Focus();
            CajaContado.SelectAll();
        }
        else
        {
            CajaObservacionFinal.Focus();
            CajaObservacionFinal.CaretIndex = CajaObservacionFinal.Text.Length;
        }
    }

    // ───────────────────────────── Paso 1: contar ─────────────────────────────

    private void CajaContado_TextChanged(object sender, TextChangedEventArgs e)
    {
        TextoError.Text = "";
    }

    private async Task CerrarAsync()
    {
        TextoError.Text = "";
        if (string.IsNullOrWhiteSpace(CajaContado.Text) || !Numeros.IntentarLeerPrecio(CajaContado.Text, out var contado))
        {
            ErrorConteo("Escriba el total contado, por ejemplo 350000 o 350.000.");
            return;
        }

        var datos = new CerrarTurnoDto(contado, CajaObservaciones.Text);
        if (datos.Validar() is { Count: > 0 } errores)
        {
            ErrorConteo(string.Join(" ", errores.Values.SelectMany(v => v)));
            return;
        }

        if (MessageBox.Show(Window.GetWindow(this)!, $"¿Cerrar el turno con {contado:C0} contados?\n\nDespués de cerrar ya no se puede vender en este turno.",
                "Cerrar turno", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            CajaContado.Focus();
            return;
        }

        _ocupado = true;
        BotonCerrar.IsEnabled = false;
        try
        {
            var cerrado = await _api.CerrarTurnoAsync(_turno.Id, datos);
            try
            {
                _negocio = await _impresion.NegocioAsync();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                // Sin los datos del negocio la tirilla sale sin el nombre; no importa.
            }
            MostrarResultado(cerrado);
        }
        catch (ErrorApiException ex)
        {
            ErrorConteo(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorConteo("No se pudo conectar con el servidor. Intente de nuevo (si alcanzó a cerrarse, le avisará).");
        }
        finally
        {
            _ocupado = false;
            BotonCerrar.IsEnabled = true;
        }
    }

    private void ErrorConteo(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        CajaContado.Focus();
        CajaContado.SelectAll();
    }

    // ───────────────────────────── Paso 2: resultado ─────────────────────────────

    private void MostrarResultado(TurnoDto t)
    {
        _cerrado = t;
        TextoMensaje.Text = "";
        TextoSubtitulo.Text = $"Caja {t.NumeroCaja} · {t.Cajero} · De {t.AbiertoEl.ToLocalTime():dd/MM/yyyy h:mm tt} a {t.CerradoEl?.ToLocalTime():dd/MM/yyyy h:mm tt}" +
                              (t.CerradoPor is not null && t.CerradoPor != t.Cajero ? $" · Cerró: {t.CerradoPor}" : "");

        // Pasos: el 1 queda hecho (✓ oscuro) y el 2 en naranja.
        CirculoPaso1.Background = (Brush)FindResource("Oscuro");
        NumeroPaso1.Text = "✓";
        NumeroPaso1.Foreground = Brushes.White;
        TextoPaso1.FontWeight = FontWeights.Normal;
        TextoPaso1.Foreground = (Brush)FindResource("TextoSuave");
        CirculoPaso2.Background = (Brush)FindResource("Acento");
        NumeroPaso2.Foreground = (Brush)FindResource("Oscuro");
        TextoPaso2.FontWeight = FontWeights.SemiBold;
        TextoPaso2.Foreground = (Brush)FindResource("Texto");

        Paso1.Visibility = AtajosPaso1.Visibility = Visibility.Collapsed;
        Paso2.Visibility = AtajosPaso2.Visibility = Visibility.Visible;

        var diferencia = t.Diferencia ?? 0;
        var (titulo, simbolo, color, suave, tarjeta) = diferencia switch
        {
            0 => ("LA CAJA CUADRA", "✓", "Exito", "ExitoSuave", TarjetaCuadro),
            > 0 => ("SOBRA DINERO", "+", "Amarillo", "AmarilloSuave", TarjetaSobra),
            _ => ("FALTA DINERO", "!", "Rojo", "RojoSuave", TarjetaFalta),
        };
        var pincel = (Brush)FindResource(color);
        BordeResultado.Background = (Brush)FindResource(suave);
        BordeResultado.BorderBrush = pincel;
        IconoResultado.Background = pincel;
        SimboloResultado.Text = simbolo;
        TextoResultado.Text = titulo;
        TextoResultado.Foreground = pincel;
        TextoDetalleResultado.Text = $"Debería haber {t.EfectivoEsperado:C0} y se contaron {t.EfectivoContado:C0}.";
        TextoDiferencia.Text = diferencia switch
        {
            0 => 0m.ToString("C0"),
            > 0 => "+" + diferencia.ToString("C0"),
            _ => "-" + (-diferencia).ToString("C0"),
        };
        TextoDiferencia.Foreground = pincel;

        tarjeta.Opacity = 1;
        tarjeta.Background = (Brush)FindResource("Superficie");
        tarjeta.BorderBrush = pincel;
        tarjeta.BorderThickness = new Thickness(2);

        TextoReglaObservacion.Text = diferencia == 0
            ? "La caja cuadró. Si quiere, deje una nota (es opcional)."
            : (diferencia > 0 ? "Sobra" : "Falta") + " dinero. Si sabe qué pudo pasar, escríbalo aquí (es opcional).";

        CajaObservacionFinal.Text = t.Observaciones ?? "";
        if (!_impresion.Configuracion.HayImpresora)
        {
            BotonImprimir.IsEnabled = false;
            BotonImprimir.ToolTip = "Esta caja no tiene impresora (se configura en Ajustes).";
        }

        DibujarTirilla();
        Dispatcher.BeginInvoke(Enfocar, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void CajaObservacionFinal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_cerrado is null)
            return;
        ErrorObservacion.Text = "";
        DibujarTirilla();
    }

    /// <summary>La tirilla del cierre, con las mismas líneas que salen en la impresora (y la observación que se está escribiendo).</summary>
    private void DibujarTirilla()
    {
        if (_cerrado is not { } turno)
            return;
        var observacion = string.IsNullOrWhiteSpace(CajaObservacionFinal.Text) ? null : CajaObservacionFinal.Text.Trim();
        var lineas = DisenoTiquete.Cierre(_negocio, turno with { Observaciones = observacion }, _impresion.Configuracion.Columnas);

        var rojo = (Brush)FindResource("Rojo");
        var amarillo = (Brush)FindResource("Amarillo");
        PanelTirilla.Children.Clear();
        foreach (var linea in lineas)
        {
            var texto = new TextBlock
            {
                Text = linea.Texto,
                TextWrapping = TextWrapping.NoWrap,
                FontWeight = linea.Negrita ? FontWeights.Bold : FontWeights.Normal,
                FontSize = linea.Grande ? 22 : 14,
                Margin = new Thickness(0, linea.Grande ? 4 : 1, 0, linea.Grande ? 4 : 1),
                TextAlignment = linea.Alineacion switch
                {
                    Alineacion.Centro => TextAlignment.Center,
                    Alineacion.Derecha => TextAlignment.Right,
                    _ => TextAlignment.Left,
                },
            };
            if (linea.Texto.Contains("FALTA "))
                texto.Foreground = rojo;
            else if (linea.Texto.Contains("SOBRA "))
                texto.Foreground = amarillo;
            PanelTirilla.Children.Add(texto);
        }
    }

    /// <summary>Guarda la observación si cambió. Devuelve false si no se pudo guardar.</summary>
    private async Task<bool> GuardarObservacionAsync()
    {
        var turno = _cerrado!;
        var datos = new ObservacionCierreDto(CajaObservacionFinal.Text);
        if (datos.Validar() is { Count: > 0 } errores)
        {
            SystemSounds.Beep.Play();
            ErrorObservacion.Text = string.Join(" ", errores.Values.SelectMany(v => v));
            CajaObservacionFinal.Focus();
            return false;
        }

        var nueva = string.IsNullOrWhiteSpace(datos.Observaciones) ? null : datos.Observaciones.Trim();
        if (nueva == turno.Observaciones)
            return true;

        try
        {
            _cerrado = await _api.GuardarObservacionCierreAsync(turno.Id, datos);
            return true;
        }
        catch (ErrorApiException ex)
        {
            SystemSounds.Beep.Play();
            ErrorObservacion.Text = ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Sin conexión: el turno ya está cerrado; la observación se puede perder, pero no se queda atascado aquí.
            var salir = MessageBox.Show(Window.GetWindow(this)!,
                "No se pudo guardar la observación porque no hay conexión con el servidor.\n\n" +
                "El turno sí quedó cerrado. ¿Seguir sin guardar la observación?",
                "Cierre de caja", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!salir)
                MostrarError("No se pudo conectar con el servidor: " + ex.Message);
            return salir;
        }
    }

    private async Task TerminarAsync()
    {
        if (_cerrado is null || _ocupado)
            return;
        _ocupado = true;
        try
        {
            if (!await GuardarObservacionAsync())
                return;
            _terminado = true;
        }
        finally
        {
            _ocupado = false;
        }
        Terminado?.Invoke(_cerrado!);
    }

    private async Task ImprimirAsync()
    {
        if (_cerrado is null || _ocupado || !BotonImprimir.IsEnabled)
            return;
        _ocupado = true;
        try
        {
            // Primero la observación, para que salga en la tirilla.
            if (!await GuardarObservacionAsync())
                return;
            await _impresion.ImprimirCierreAsync(_cerrado!);
            MarcaImpreso.Visibility = Visibility.Visible;
            MostrarInfo("Se imprimió el cierre. Presione Enter para terminar.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    // ───────────────────────────── Botones y ayudantes ─────────────────────────────

    private void Cerrar_Click(object sender, RoutedEventArgs e) => Lanzar(CerrarAsync);

    private void Volver_Click(object sender, RoutedEventArgs e) => Volver?.Invoke();

    private void Terminar_Click(object sender, RoutedEventArgs e) => Lanzar(TerminarAsync);

    private void Imprimir_Click(object sender, RoutedEventArgs e) => Lanzar(ImprimirAsync);

    private async void Lanzar(Func<Task> tarea)
    {
        try
        {
            await tarea();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError(ex.Message);
        }
    }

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

}
