using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Respaldos;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Ajustes (F10, solo administrador): datos del negocio para el tiquete y formato de la balanza (iguales para
/// todas las cajas, se guardan en el servidor), impresora de esta caja (se guarda en este PC) y copias de
/// seguridad (en el servidor). A la derecha, según la sección: vista previa del tiquete, probar una etiqueta
/// de la balanza o el estado de las copias.
/// </summary>
public partial class PaginaAjustes : UserControl, IPagina
{
    private const string SinImpresora = "(Esta caja no imprime)";
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private readonly ConsultasPagina _consultas = new();
    private readonly ServicioImpresion _impresion;
    private readonly int _numeroCaja;
    private readonly string _cajero;

    // Lo que había al abrir (o al guardar), para saber si hay cambios sin guardar.
    private DatosNegocioDto? _negocioCargado;
    private ConfiguracionImpresora _impresoraCargada;
    private EstadoRespaldosDto? _respaldosCargados;

    private bool _listo;     // false mientras se construye la página (los eventos de cambio no hacen nada)
    private bool _ocupado;

    /// <summary>Se guardó todo: la ventana principal vuelve a la venta.</summary>
    public event Action? Guardado;

    /// <summary>Se presionó Cancelar: la ventana principal vuelve a la venta (preguntando si hay cambios).</summary>
    public event Action? Cancelado;
    public event Action<EstadoLicenciaDto>? LicenciaActualizada;

    public PaginaAjustes(ClienteApi api, ServicioImpresion impresion, int numeroCaja, string cajero)
    {
        InitializeComponent();
        _api = api;
        _impresion = impresion;
        _numeroCaja = numeroCaja;
        _cajero = cajero;
        _impresoraCargada = impresion.Configuracion;

        MostrarImpresora(_impresoraCargada);
        _listo = true;
        ActualizarBalanza();
        ActualizarVistas();
        Loaded += async (_, _) =>
        {
            await CargarAsync();
            await CargarLicenciaAsync();
        };
    }

    private async Task CargarLicenciaAsync()
    {
        try
        {
            if (await _api.ObtenerLicenciaAsync(_consultas.Token) is { } estado)
                MostrarLicencia(estado);
            CodigoEquipo.Text = await _api.ObtenerEquipoLicenciaAsync(_consultas.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas)
                CodigoEquipo.Text = ex.Message;
        }
    }

    private void MostrarLicencia(EstadoLicenciaDto estado)
    {
        TextoEstadoLicencia.Text = estado.VencePruebaUtc is { } vence
            ? $"{estado.Mensaje} Fin de la prueba: {vence.ToLocalTime():dd/MM/yyyy HH:mm}."
            : estado.Mensaje;
        LicenciaActualizada?.Invoke(estado);
    }

    private async void ImportarLicencia_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new OpenFileDialog { Filter = "Licencia de Afin POS (*.lic)|*.lic" };
        if (dialogo.ShowDialog(Window.GetWindow(this)) == true)
            await ImportarLicenciaAsync(dialogo.FileName);
    }

    private async Task ImportarLicenciaAsync(string archivo)
    {
        BotonLicenciaLocal.IsEnabled = false;
        try
        {
            if (new FileInfo(archivo).Length > 16 * 1024)
                throw new IOException("El archivo supera el tamaño permitido.");
            var contenido = await File.ReadAllTextAsync(archivo, _consultas.Token);
            MostrarLicencia(await _api.ImportarLicenciaLocalAsync(contenido, _consultas.Token));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ErrorApiException
                                   or IOException or UnauthorizedAccessException)
        {
            if (!_consultas.Canceladas)
                TextoEstadoLicencia.Text = ex.Message;
        }
        finally
        {
            BotonLicenciaLocal.IsEnabled = true;
        }
    }

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            var seccion = e.Key switch
            {
                Key.D1 or Key.NumPad1 => SeccionNegocio,
                Key.D2 or Key.NumPad2 => SeccionBalanza,
                Key.D3 or Key.NumPad3 => SeccionImpresora,
                Key.D4 or Key.NumPad4 => SeccionCopias,
                Key.D5 or Key.NumPad5 => SeccionPrograma,
                _ => null,
            };
            if (seccion is null)
                return false;
            seccion.IsChecked = true;
            return true;
        }

        if (e.Key != Key.Enter)
            return false;

        // Enter en los textos largos hace un renglón nuevo; en una lista abierta, escoge.
        if (CajaEncabezado.IsKeyboardFocusWithin || CajaMensajePie.IsKeyboardFocusWithin
            || ListaImpresoras.IsDropDownOpen || ListaCuando.IsDropDownOpen)
            return false;

        if (CajaProbarEtiqueta.IsKeyboardFocusWithin)
            _ = ProbarEtiquetaAsync();
        else
            _ = GuardarAsync();
        return true;
    }

    public bool PuedeSalir()
    {
        if (_ocupado)
            return false;
        if (!HayCambios())
            return true;
        return MessageBox.Show(Window.GetWindow(this)!, "Hay ajustes sin guardar. ¿Salir sin guardarlos?", "Cambios sin guardar",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    public void AlSalir() => _consultas.Cancelar();

    public void Enfocar()
    {
        if (!_consultas.Canceladas && CampoInicial() is { } campo)
        {
            campo.Focus();
            if (campo is TextBox caja)
                caja.SelectAll();
        }
    }

    private Control? CampoInicial() =>
        SeccionBalanza.IsChecked == true ? CajaBalanzaPrefijo
        : SeccionImpresora.IsChecked == true ? ListaImpresoras
        : SeccionCopias.IsChecked == true ? CajaCarpetaCopias
        : SeccionPrograma.IsChecked == true ? CajaDescuentoMaximo
        : CajaNombre;

    // ───────────────────────────── Cargar ─────────────────────────────

    private async Task CargarAsync()
    {
        if (_consultas.Canceladas)
            return;

        try
        {
            var negocio = await _api.ObtenerNegocioAsync(_consultas.Token);
            if (_consultas.Canceladas)
                return;

            _negocioCargado = negocio;
            MostrarNegocio(_negocioCargado);
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (_consultas.Canceladas)
                return;

            MostrarError("No se pudieron traer los datos del negocio: " + ex.Message + " Puede configurar la impresora igual.");
        }
        Enfocar();
        await CargarRespaldosAsync();
    }

    // ───────────────────────────── Secciones ─────────────────────────────

    private bool _ajustesCompactos;
    private bool _verVistaPrevia;

    private void Distribucion_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _ajustesCompactos = e.NewSize.Width < 1110;
        if (!_ajustesCompactos)
            _verVistaPrevia = false;
        ColumnaSecciones.Width = new GridLength(_ajustesCompactos ? 205 : 270);
        SeparadorVista.Width = new GridLength(_ajustesCompactos ? 0 : 18);
        ColumnaVista.MinWidth = _ajustesCompactos ? 0 : 380;
        ColumnaVista.Width = _ajustesCompactos ? new GridLength(0) : new GridLength(0.62, GridUnitType.Star);
        ColumnaEtiquetasNegocio.Width = new GridLength(_ajustesCompactos ? 0.9 : 1, GridUnitType.Star);
        if (!_ajustesCompactos)
            ColumnaEtiquetasNegocio.Width = new GridLength(230);
        PanelFormulario.Padding = _ajustesCompactos ? new Thickness(16, 12, 16, 12) : new Thickness(30, 26, 30, 22);
        Grid.SetColumn(PanelVistaPrevia, _ajustesCompactos ? 2 : 4);
        ActualizarDistribucion();
    }

    private void VistaPrevia_Click(object sender, RoutedEventArgs e)
    {
        _verVistaPrevia = !_verVistaPrevia;
        ActualizarDistribucion();
        if (!_verVistaPrevia)
            Enfocar();
    }

    private void ActualizarDistribucion()
    {
        BotonVistaPrevia.Visibility = _ajustesCompactos ? Visibility.Visible : Visibility.Collapsed;
        BotonVistaPrevia.Content = _verVistaPrevia ? "Volver al formulario" : "Vista previa";
        PanelFormulario.Visibility = _verVistaPrevia ? Visibility.Collapsed : Visibility.Visible;
        PanelVistaPrevia.Visibility = !_ajustesCompactos || _verVistaPrevia ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Seccion_Checked(object sender, RoutedEventArgs e)
    {
        if (!_listo)
            return;

        static Visibility Ver(bool si) => si ? Visibility.Visible : Visibility.Collapsed;
        var negocio = SeccionNegocio.IsChecked == true;
        var balanza = SeccionBalanza.IsChecked == true;
        var impresora = SeccionImpresora.IsChecked == true;
        var copias = SeccionCopias.IsChecked == true;
        var programa = SeccionPrograma.IsChecked == true;

        PanelNegocio.Visibility = Ver(negocio);
        PanelPrograma.Visibility = Ver(programa);
        // La vista previa del tiquete sirve también para ver cómo queda con o sin IVA.
        DerechaNegocio.Visibility = Ver(negocio || programa);
        PanelBalanza.Visibility = DerechaBalanza.Visibility = Ver(balanza);
        PanelImpresora.Visibility = DerechaImpresora.Visibility = Ver(impresora);
        PanelCopias.Visibility = DerechaCopias.Visibility = Ver(copias);

        ActualizarVistas();
        Dispatcher.InvokeAsync(Enfocar, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void IrASeccion(RadioButton seccion) => seccion.IsChecked = true;

    // ───────────────────────────── Datos del negocio ─────────────────────────────

    private void MostrarNegocio(DatosNegocioDto d)
    {
        _listo = false;
        CajaNombre.Text = d.Nombre;
        CajaRazonSocial.Text = d.RazonSocial ?? "";
        CajaNit.Text = d.Nit ?? "";
        CajaDireccion.Text = d.Direccion ?? "";
        CajaCiudad.Text = d.Ciudad ?? "";
        CajaTelefono.Text = d.Telefono ?? "";
        CajaEncabezado.Text = d.Encabezado ?? "";
        CajaMensajePie.Text = d.MensajePie ?? "";
        CajaDescuentoMaximo.Text = d.DescuentoMaximoCajero.ToString("0.##", Colombia) + " %";
        CasillaCobraIva.IsChecked = d.CobraIva;

        var balanza = d.FormatoBalanza;
        CajaBalanzaPrefijo.Text = balanza.Prefijo;
        CajaBalanzaDigitosCodigo.Text = balanza.DigitosCodigo.ToString(Colombia);
        CajaBalanzaDigitosPeso.Text = balanza.DigitosPeso.ToString(Colombia);
        CajaBalanzaDecimales.Text = balanza.DecimalesPeso.ToString(Colombia);
        _listo = true;

        ActualizarBalanza();
        ActualizarVistas();
    }

    private DatosNegocioDto NegocioDelFormulario() => new DatosNegocioDto(
        CajaNombre.Text, CajaRazonSocial.Text, CajaNit.Text, CajaDireccion.Text, CajaCiudad.Text,
        CajaTelefono.Text, CajaEncabezado.Text, CajaMensajePie.Text, LeerDescuentoMaximo(), BalanzaDelFormulario(),
        CasillaCobraIva.IsChecked == true).Limpio();

    /// <summary>
    /// Lo guardado, listo para compararlo con el formulario. Si la balanza nunca se configuró llega vacía
    /// (null), pero el formulario siempre muestra el formato común: se ponen iguales para no avisar
    /// "ajustes sin guardar" cuando no se cambió nada.
    /// </summary>
    private static DatosNegocioDto ParaComparar(DatosNegocioDto guardado)
    {
        var limpio = guardado.Limpio();
        return limpio with { Balanza = limpio.FormatoBalanza };
    }

    /// <summary>Lee el tope de descuento ("10", "12,5" o "10 %"). Si no es un número devuelve -1 (Validar lo rechaza).</summary>
    private decimal LeerDescuentoMaximo()
    {
        var limpio = CajaDescuentoMaximo.Text.Replace("%", "").Trim().Replace('.', ',');
        return decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint, Colombia, out var valor) ? valor : -1;
    }

    private void Negocio_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_listo)
            ActualizarVistas();
    }

    private void CobraIva_Cambio(object sender, RoutedEventArgs e)
    {
        if (_listo)
            ActualizarVistas();
    }

    // ───────────────────────────── Vista previa del tiquete ─────────────────────────────

    /// <summary>Redibuja la vista previa que se está viendo (negocio o impresora) con lo que hay escrito.</summary>
    private void ActualizarVistas()
    {
        if (!_listo)
            return;

        var columnas = ColumnasEscritas() ?? DisenoTiquete.ColumnasPapel80;
        var lineas = DisenoTiquete.Venta(NegocioDelFormulario(), VentaDeEjemplo(), _cajero, columnas);
        var sinTildes = CasillaTildes.IsChecked == true;

        if (SeccionNegocio.IsChecked == true)
            DibujarTiquete(TiqueteNegocio, lineas, columnas, sinTildes);

        if (SeccionImpresora.IsChecked == true)
        {
            DibujarTiquete(TiqueteImpresora, lineas, columnas, sinTildes);
            // El papel de 58 mm se ve más angosto que el de 80 mm.
            CajaVistaImpresora.MaxWidth = columnas <= DisenoTiquete.ColumnasPapel58 ? 290 : double.PositiveInfinity;
            TituloVistaImpresora.Text = OpcionPapel58.IsChecked == true ? "VISTA PREVIA · 58 MM"
                : OpcionPapel80.IsChecked == true ? "VISTA PREVIA · 80 MM"
                : $"VISTA PREVIA · {columnas} LETRAS";

            var renglones = int.TryParse(CajaLineasFinales.Text.Trim(), out var n) ? n : 0;
            TextoCorte.Text = $"↓ {renglones} renglones en blanco" + (CasillaCortar.IsChecked == true ? "  ·  ✂ corte" : "");
            ActualizarEstadoImpresora();
        }
    }

    /// <summary>Pinta las líneas del tiquete con letra de máquina, cada una del ancho del papel.</summary>
    private void DibujarTiquete(Panel destino, IReadOnlyList<LineaTiquete> lineas, int columnas, bool sinTildes)
    {
        destino.Children.Clear();
        var fuente = (FontFamily)FindResource("Recibo");
        var color = (Brush)FindResource("Texto");
        foreach (var linea in lineas)
        {
            // Las líneas grandes se imprimen al doble de ancho: les cabe la mitad de letras.
            var ancho = linea.Grande ? columnas / 2 : columnas;
            var texto = sinTildes ? DisenoTiquete.SinTildes(linea.Texto) : linea.Texto;
            var bloque = new TextBlock
            {
                Text = Alinear(texto, ancho, linea.Alineacion),
                FontFamily = fuente,
                FontSize = 13,
                Foreground = color,
                FontWeight = linea.Negrita ? FontWeights.Bold : FontWeights.Normal,
            };
            if (linea.Grande)
                bloque.LayoutTransform = new ScaleTransform(2, 2);
            destino.Children.Add(bloque);
        }
    }

    private static string Alinear(string texto, int ancho, Alineacion alineacion)
    {
        if (texto.Length >= ancho)
            return texto;
        return alineacion switch
        {
            Alineacion.Derecha => texto.PadLeft(ancho),
            Alineacion.Centro => texto.PadLeft((ancho + texto.Length) / 2).PadRight(ancho),
            _ => texto.PadRight(ancho),
        };
    }

    /// <summary>Una venta inventada, solo para ver cómo queda el tiquete.</summary>
    private VentaDto VentaDeEjemplo()
    {
        // Si el negocio no cobra IVA, el ejemplo va sin IVA (así sale el tiquete).
        if (CasillaCobraIva.IsChecked != true)
        {
            var sinIva = new List<DetalleVentaDto>
            {
                new(0, "", "Agua Cristal 600 ml", 1, 3_000, 0, 3_000, 0, 3_000),
                new(0, "", "Arroz Diana 500 g", 1, 2_800, 0, 2_800, 0, 2_800),
                new(0, "", "Sal Refisal 500 g", 1, 1_000, 0, 1_000, 0, 1_000),
            };
            return new VentaDto(20, DateTimeOffset.Now, _numeroCaja, 6_800, 0, 6_800, MetodoPago.Efectivo, 10_000, 3_200,
                [new PagoDto(MetodoPago.Efectivo, 10_000)], sinIva, [new ResumenIvaDto(0, 6_800, 0, 6_800)]);
        }

        var lineas = new List<DetalleVentaDto>
        {
            new(0, "", "Agua Cristal 600 ml", 1, 3_000, 19, 2_521, 479, 3_000),
            new(0, "", "Arroz Diana 500 g", 1, 2_800, 0, 2_800, 0, 2_800),
            new(0, "", "Sal Refisal 500 g", 1, 1_000, 0, 1_000, 0, 1_000),
        };
        return new VentaDto(20, DateTimeOffset.Now, _numeroCaja, 6_321, 479, 6_800, MetodoPago.Efectivo, 10_000, 3_200,
            [new PagoDto(MetodoPago.Efectivo, 10_000)], lineas,
            [new ResumenIvaDto(19, 2_521, 479, 3_000), new ResumenIvaDto(0, 3_800, 0, 3_800)]);
    }

    // ───────────────────────────── Balanza ─────────────────────────────

    /// <summary>El formato de la balanza escrito (los números no válidos quedan en -1 y Validar los rechaza).</summary>
    private FormatoBalanza BalanzaDelFormulario()
    {
        static int Leer(string texto) => int.TryParse(texto.Trim(), out var n) ? n : -1;
        return new(CajaBalanzaPrefijo.Text.Trim(), Leer(CajaBalanzaDigitosCodigo.Text), Leer(CajaBalanzaDigitosPeso.Text),
            Leer(CajaBalanzaDecimales.Text));
    }

    private void Balanza_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_listo)
            return;
        ActualizarBalanza();
        // Si ya había una etiqueta de prueba, se vuelve a leer con el formato nuevo.
        if (CajaProbarEtiqueta.Text.Trim().Length > 0)
            _ = ProbarEtiquetaAsync();
    }

    /// <summary>Dibuja la etiqueta de ejemplo (prefijo, código, relleno, peso, control) o dice qué está mal.</summary>
    private void ActualizarBalanza()
    {
        var f = BalanzaDelFormulario();
        MarcarFormatoComun(f);
        PanelEjemplo.Children.Clear();

        var errores = f.Validar();
        if (errores.Count > 0)
        {
            TextoEjemploBalanza.Foreground = (Brush)FindResource("Rojo");
            TextoEjemploBalanza.Text = string.Join("\n", errores.Values.SelectMany(v => v));
            return;
        }

        // Ejemplo: producto 1, 0,755 kg (o lo que quepa con esos decimales).
        var codigo = "1".PadLeft(f.DigitosCodigo, '0');
        var pesoEnteros = (long)(0.755m * Potencia10(f.DecimalesPeso));
        var peso = pesoEnteros.ToString(CultureInfo.InvariantCulture).PadLeft(f.DigitosPeso, '0');
        var relleno = new string('0', f.DigitosRelleno);
        var control = DigitoControl(f.Prefijo + codigo + relleno + peso);

        AgregarBloque(f.Prefijo, "prefijo", "Oscuro", Brushes.White);
        AgregarBloque(codigo, "código", "Acento", (Brush)FindResource("Oscuro"));
        if (relleno.Length > 0)
            AgregarBloque(relleno, "relleno", "BordeFuerte", (Brush)FindResource("TextoSuave"));
        AgregarBloque(peso, "peso", "AcentoSuave", (Brush)FindResource("Oscuro"));
        AgregarBloque(control.ToString(CultureInfo.InvariantCulture), "control", "Superficie", (Brush)FindResource("TextoSuave"));

        TextoEjemploBalanza.Foreground = (Brush)FindResource("Texto");
        TextoEjemploBalanza.Inlines.Clear();
        TextoEjemploBalanza.Inlines.Add(new System.Windows.Documents.Run("Se lee como: producto con código de balanza "));
        TextoEjemploBalanza.Inlines.Add(new System.Windows.Documents.Run("1") { FontWeight = FontWeights.Bold });
        TextoEjemploBalanza.Inlines.Add(new System.Windows.Documents.Run(", "));
        TextoEjemploBalanza.Inlines.Add(new System.Windows.Documents.Run(
            (pesoEnteros / Potencia10(f.DecimalesPeso)).ToString("0.###", Colombia) + " kg") { FontWeight = FontWeights.Bold });
        TextoEjemploBalanza.Inlines.Add(new System.Windows.Documents.Run("."));
    }

    private void AgregarBloque(string digitos, string nombre, string fondo, Brush letra)
    {
        var caja = new Border
        {
            Background = (Brush)FindResource(fondo),
            BorderBrush = (Brush)FindResource("Borde"),
            BorderThickness = new Thickness(fondo == "Superficie" ? 1 : 0),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6, 12, 6),
            Child = new TextBlock
            {
                Text = digitos,
                FontFamily = (FontFamily)FindResource("Recibo"),
                FontSize = 26,
                FontWeight = FontWeights.SemiBold,
                Foreground = letra,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        var bloque = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        bloque.Children.Add(caja);
        bloque.Children.Add(new TextBlock
        {
            Text = nombre,
            FontSize = 13,
            Foreground = (Brush)FindResource("TextoSuave"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        });
        PanelEjemplo.Children.Add(bloque);
    }

    /// <summary>Dígito de control EAN-13 para los 12 primeros números.</summary>
    private static int DigitoControl(string doce)
    {
        var suma = 0;
        for (var i = 0; i < 12 && i < doce.Length; i++)
            suma += (doce[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (10 - suma % 10) % 10;
    }

    private static decimal Potencia10(int n)
    {
        var r = 1m;
        for (var i = 0; i < n; i++)
            r *= 10;
        return r;
    }

    /// <summary>Pone en negro el formato común que coincide con lo escrito.</summary>
    private void MarcarFormatoComun(FormatoBalanza f)
    {
        var actual = $"{f.Prefijo}|{f.DigitosCodigo}|{f.DigitosPeso}|{f.DecimalesPeso}";
        foreach (var boton in new[] { Formato1, Formato2, Formato3 })
        {
            var marcado = (string)boton.Tag == actual;
            boton.Background = (Brush)FindResource(marcado ? "Oscuro" : "Chip");
            boton.Foreground = marcado ? Brushes.White : (Brush)FindResource("Texto");
            boton.FontWeight = marcado ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void Formato_Click(object sender, RoutedEventArgs e)
    {
        var partes = ((string)((Button)sender).Tag).Split('|');
        _listo = false;
        CajaBalanzaPrefijo.Text = partes[0];
        CajaBalanzaDigitosCodigo.Text = partes[1];
        CajaBalanzaDigitosPeso.Text = partes[2];
        CajaBalanzaDecimales.Text = partes[3];
        _listo = true;
        Balanza_TextChanged(this, null!);
    }

    private void ProbarEtiqueta_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_listo)
            return;
        var texto = CajaProbarEtiqueta.Text.Trim();
        if (texto.Length == 0)
            BordeLectura.Visibility = Visibility.Collapsed;
        else if (texto.Length == FormatoBalanza.LargoEan13)
            _ = ProbarEtiquetaAsync(); // el lector termina de escribir los 13 números
    }

    // Para no mostrar el resultado de una lectura vieja si se escribió otra mientras se buscaba el producto.
    private int _lecturaActual;

    /// <summary>Lee la etiqueta escrita con el formato que está en pantalla y busca el producto.</summary>
    private async Task ProbarEtiquetaAsync()
    {
        if (_consultas.Canceladas)
            return;

        var numero = ++_lecturaActual;
        var codigo = CajaProbarEtiqueta.Text.Trim();
        var formato = BalanzaDelFormulario();

        if (codigo.Length == 0)
        {
            BordeLectura.Visibility = Visibility.Collapsed;
            return;
        }
        if (formato.Validar().Count > 0)
        {
            MostrarLectura(false, "Primero corrija el formato de la balanza (a la izquierda).");
            return;
        }

        var lectura = CodigoBalanza.Interpretar(codigo, formato, out var error);
        if (error is not null)
        {
            MostrarLectura(false, error);
            return;
        }
        if (lectura is null)
        {
            MostrarLectura(false, codigo.Length != FormatoBalanza.LargoEan13 || !codigo.All(char.IsAsciiDigit)
                ? "Una etiqueta de balanza tiene 13 números."
                : $"Ese código no empieza por {formato.Prefijo}: con este formato no es de la balanza.");
            return;
        }

        ProductoDto? producto;
        try
        {
            producto = await _api.ObtenerPorCodigoBalanzaAsync(lectura.CodigoProducto, _consultas.Token);
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas && numero == _lecturaActual)
                MostrarLectura(false, "No se pudo buscar el producto: " + ex.Message);
            return;
        }
        if (_consultas.Canceladas || numero != _lecturaActual)
            return;

        var peso = lectura.Peso.ToString("0.000", Colombia) + " kg";
        if (producto is null)
        {
            MostrarLectura(false, $"Se leyó el código {lectura.CodigoProducto} con {peso}. Revisa el código de barras del producto y la opción Granel en Productos.");
            return;
        }

        MostrarLectura(true, "✓ Se leyó bien");
        LecturaProducto.Text = $"{producto.Nombre} ({lectura.CodigoProducto})";
        LecturaPeso.Text = peso;
        LecturaPrecio.Text = producto.PrecioVenta.ToString("C0", Colombia);
        LecturaTotal.Text = Math.Round(producto.PrecioVenta * lectura.Peso, 0, MidpointRounding.AwayFromZero).ToString("C0", Colombia);
    }

    private void MostrarLectura(bool bien, string titulo)
    {
        BordeLectura.Visibility = Visibility.Visible;
        BordeLectura.Background = (Brush)FindResource(bien ? "ExitoSuave" : "RojoSuave");
        BordeLectura.BorderBrush = bien ? new SolidColorBrush(Color.FromRgb(0xBF, 0xE6, 0xCD)) : (Brush)FindResource("RojoSuave");
        TituloLectura.Foreground = (Brush)FindResource(bien ? "Exito" : "Rojo");
        TituloLectura.Text = titulo;
        DatosLectura.Visibility = bien ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────────────────────────── Impresora ─────────────────────────────

    private void MostrarImpresora(ConfiguracionImpresora c)
    {
        LlenarImpresoras(c.NombreImpresora);

        if (c.Columnas == DisenoTiquete.ColumnasPapel80)
            OpcionPapel80.IsChecked = true;
        else if (c.Columnas == DisenoTiquete.ColumnasPapel58)
            OpcionPapel58.IsChecked = true;
        else
            OpcionPapelOtro.IsChecked = true;
        CajaColumnas.Text = c.Columnas.ToString(CultureInfo.InvariantCulture);
        SincronizarVista();

        ListaCuando.SelectedIndex = (int)c.ImprimirTiquete;
        CasillaCortar.IsChecked = c.CortarPapel;
        CasillaCajon.IsChecked = c.AbrirCajon;
        CasillaTildes.IsChecked = c.QuitarTildes;
        CajaLineasFinales.Text = c.LineasFinales.ToString(CultureInfo.InvariantCulture);
    }

    private void LlenarImpresoras(string? seleccionada)
    {
        var nombres = new List<string> { SinImpresora };
        nombres.AddRange(ImpresoraRaw.Instaladas());
        // Si la guardada ya no aparece (apagada, desinstalada), se deja en la lista para no perderla.
        if (!string.IsNullOrWhiteSpace(seleccionada) && !nombres.Contains(seleccionada))
            nombres.Add(seleccionada);

        ListaImpresoras.ItemsSource = nombres;
        ListaImpresoras.SelectedItem = string.IsNullOrWhiteSpace(seleccionada) ? SinImpresora : seleccionada;
    }

    private void Recargar_Click(object sender, RoutedEventArgs e)
    {
        LlenarImpresoras(ListaImpresoras.SelectedItem as string is { } s && s != SinImpresora ? s : null);
        ActualizarEstadoImpresora();
        MostrarInfo("Lista de impresoras actualizada.");
    }

    private void Impresora_Cambio(object sender, SelectionChangedEventArgs e)
    {
        if (_listo)
            ActualizarEstadoImpresora();
    }

    /// <summary>Abajo de la vista previa: si la impresora escogida está instalada en este computador.</summary>
    private void ActualizarEstadoImpresora()
    {
        var nombre = ListaImpresoras.SelectedItem as string;
        if (nombre is null || nombre == SinImpresora)
        {
            PuntoImpresora.Fill = (Brush)FindResource("BordeFuerte");
            TituloEstadoImpresora.Text = "Esta caja no imprime";
            TextoEstadoImpresora.Text = "Las ventas se cobran sin tiquete. Escoja una impresora para imprimir.";
        }
        else if (ImpresoraRaw.Instaladas().Contains(nombre))
        {
            PuntoImpresora.Fill = (Brush)FindResource("Exito");
            TituloEstadoImpresora.Text = "Impresora instalada";
            TextoEstadoImpresora.Text = $"{nombre} está en Windows. Use \"Imprimir prueba\" para revisar el ancho y las tildes.";
        }
        else
        {
            PuntoImpresora.Fill = (Brush)FindResource("Acento");
            TituloEstadoImpresora.Text = "No aparece en Windows";
            TextoEstadoImpresora.Text = $"{nombre} no está instalada en este computador (¿desinstalada o con otro nombre?).";
        }
    }

    private void Papel_Checked(object sender, RoutedEventArgs e)
    {
        if (CajaColumnas is null)
            return; // todavía se está construyendo la página

        CajaColumnas.IsEnabled = OpcionPapelOtro.IsChecked == true;
        if (OpcionPapel80.IsChecked == true)
            CajaColumnas.Text = DisenoTiquete.ColumnasPapel80.ToString(CultureInfo.InvariantCulture);
        else if (OpcionPapel58.IsChecked == true)
            CajaColumnas.Text = DisenoTiquete.ColumnasPapel58.ToString(CultureInfo.InvariantCulture);
        else if (_listo)
        {
            CajaColumnas.Focus();
            CajaColumnas.SelectAll();
        }
        SincronizarVista();
        ActualizarVistas();
    }

    /// <summary>Los botones "80 mm / 58 mm" de la vista previa siguen al ancho escogido.</summary>
    private void SincronizarVista()
    {
        if (Vista80 is null)
            return;
        var antes = _listo;
        _listo = false;
        Vista80.IsChecked = OpcionPapel80.IsChecked == true;
        Vista58.IsChecked = OpcionPapel58.IsChecked == true;
        _listo = antes;
    }

    private void Vista_Checked(object sender, RoutedEventArgs e)
    {
        if (!_listo)
            return;
        if (sender == Vista80)
            OpcionPapel80.IsChecked = true;
        else
            OpcionPapel58.IsChecked = true;
    }

    private void Impresora_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_listo)
            ActualizarVistas();
    }

    private void Impresora_Marcada(object sender, RoutedEventArgs e)
    {
        if (_listo)
            ActualizarVistas();
    }

    /// <summary>Las letras por línea escritas, o null si no son válidas.</summary>
    private int? ColumnasEscritas() =>
        int.TryParse(CajaColumnas.Text.Trim(), out var columnas)
        && columnas >= DisenoTiquete.MinimoColumnas && columnas <= DisenoTiquete.MaximoColumnas
            ? columnas
            : null;

    /// <summary>Lee la configuración de la impresora. Devuelve null y el error si algo está mal.</summary>
    private ConfiguracionImpresora? LeerImpresora(out string? error)
    {
        error = null;
        if (ColumnasEscritas() is not { } columnas)
        {
            error = $"Las letras por línea deben estar entre {DisenoTiquete.MinimoColumnas} y {DisenoTiquete.MaximoColumnas}.";
            return null;
        }
        if (!int.TryParse(CajaLineasFinales.Text.Trim(), out var lineasFinales) || lineasFinales is < 0 or > 20)
        {
            error = "Los renglones en blanco al final deben estar entre 0 y 20.";
            return null;
        }

        var nombre = ListaImpresoras.SelectedItem as string;
        return new ConfiguracionImpresora
        {
            NombreImpresora = nombre == SinImpresora ? null : nombre,
            Columnas = columnas,
            CortarPapel = CasillaCortar.IsChecked == true,
            AbrirCajon = CasillaCajon.IsChecked == true,
            QuitarTildes = CasillaTildes.IsChecked == true,
            ImprimirTiquete = ListaCuando.SelectedIndex < 0 ? CuandoImprimir.Siempre : (CuandoImprimir)ListaCuando.SelectedIndex,
            LineasFinales = lineasFinales,
        };
    }

    /// <summary>Como <see cref="LeerImpresora"/>, pero si algo está mal lleva a la sección y muestra el error.</summary>
    private ConfiguracionImpresora? ImpresoraDelFormulario()
    {
        var config = LeerImpresora(out var error);
        if (error is not null)
        {
            IrASeccion(SeccionImpresora);
            MostrarError(error);
            (ColumnasEscritas() is null ? CajaColumnas : CajaLineasFinales).Focus();
        }
        return config;
    }

    private async void Prueba_Click(object sender, RoutedEventArgs e)
    {
        if (ImpresoraDelFormulario() is not { } config)
            return;
        if (!config.HayImpresora)
        {
            MostrarError("Escoja una impresora de la lista.");
            return;
        }

        try
        {
            MostrarInfo("Imprimiendo prueba...");
            await _impresion.ImprimirPruebaAsync(config, NegocioDelFormulario());
            MostrarInfo("Prueba enviada. Revise que el texto ocupe todo el ancho y que las tildes salgan bien.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
        }
    }

    private async void Cajon_Click(object sender, RoutedEventArgs e)
    {
        if (ImpresoraDelFormulario() is not { } config)
            return;
        if (!config.HayImpresora)
        {
            MostrarError("Escoja la impresora a la que está conectado el cajón.");
            return;
        }

        try
        {
            await _impresion.AbrirCajonAsync(config);
            MostrarInfo("Se envió la orden de abrir el cajón.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo abrir el cajón: " + ex.Message);
        }
    }

    // ───────────────────────────── Copias de seguridad ─────────────────────────────

    private async Task CargarRespaldosAsync()
    {
        if (_consultas.Canceladas)
            return;

        try
        {
            var estado = await _api.EstadoRespaldosAsync(_consultas.Token);
            if (!_consultas.Canceladas)
                MostrarRespaldos(estado);
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (_consultas.Canceladas)
                return;

            PintarAvisoRespaldos(false);
            TextoRespaldos.Text = "No se pudo consultar el estado de las copias: " + ex.Message;
            TituloEstadoCopias.Text = "Sin datos";
            TextoEstadoCopias.Text = "No se pudo hablar con el servidor.";
        }
    }

    private void MostrarRespaldos(EstadoRespaldosDto estado)
    {
        _respaldosCargados = estado;
        CajaCarpetaCopias.Text = estado.Carpeta;
        CajaCarpetaExtra.Text = estado.CarpetaExtra ?? "";
        CajaHoraCopia.Text = estado.HoraDiaria;
        CajaConservar.Text = estado.Conservar.ToString(CultureInfo.InvariantCulture);

        ListaCopias.ItemsSource = estado.Copias.Select(c => new
        {
            Fecha = c.FechaHora.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia),
            Tamano = Tamano(c.TamanoBytes),
            c.Nombre,
        }).ToList();
        TextoSinCopias.Visibility = estado.Copias.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Lo que hay que revisar (si no hay nada, todo está protegido).
        var problemas = new List<string>();
        if (estado.PgDump is null)
            problemas.Add("No se encontró pg_dump.exe en el servidor: no se pueden sacar copias. Revise que PostgreSQL esté instalado.");
        if (estado.Copias.Count == 0)
            problemas.Add("Todavía no hay ninguna copia.");
        if (estado.Ultimo is { Exito: false } fallo)
            problemas.Add("La última vez falló: " + fallo.Mensaje);
        else if (estado.Ultimo?.Aviso is { } aviso)
            problemas.Add(aviso);
        var ultima = estado.Copias.FirstOrDefault();
        if (ultima is not null && DateTimeOffset.Now - ultima.FechaHora > TimeSpan.FromDays(2))
            problemas.Add("La última copia tiene más de dos días.");

        // Cuadro verde (o rojo) del centro.
        TextoRespaldos.Inlines.Clear();
        TextoRespaldos.Inlines.Add(new System.Windows.Documents.Run(estado.Automatico
            ? $"Copia automática todos los días a las {estado.HoraDiaria}. "
            : "Las copias automáticas están apagadas: solo se sacan con el botón. ") { FontWeight = FontWeights.Bold });
        TextoRespaldos.Inlines.Add(new System.Windows.Documents.Run($"Se guardan las últimas {estado.Conservar}."));
        if (ultima is not null)
            TextoRespaldos.Inlines.Add(new System.Windows.Documents.Run("\nÚltima copia: " + FechaHora(ultima.FechaHora) + "."));
        foreach (var problema in problemas)
            TextoRespaldos.Inlines.Add(new System.Windows.Documents.Run("\n⚠ " + problema));
        PintarAvisoRespaldos(problemas.Count == 0);

        // Tarjeta de estado de la derecha.
        TituloEstadoCopias.Text = problemas.Count == 0 ? "Todo protegido" : "Revise las copias";
        TextoEstadoCopias.Text = ultima is null
            ? "Todavía no hay ninguna copia."
            : "La última copia es de " + Hace(DateTimeOffset.Now - ultima.FechaHora) + ".";
        FondoEstadoCopias.Background = (Brush)FindResource(problemas.Count == 0 ? "ExitoSuave" : "RojoSuave");
        IconoEstadoCopias.Foreground = (Brush)FindResource(problemas.Count == 0 ? "Exito" : "Rojo");
        IconoEstadoCopias.Text = problemas.Count == 0 ? "" : "";
        DatoCopiasGuardadas.Text = $"{estado.Copias.Count} de {estado.Conservar}";
        DatoEspacio.Text = Tamano(estado.Copias.Sum(c => c.TamanoBytes));
        DatoProxima.Text = estado.Automatico ? ProximaCopia(estado.HoraDiaria) : "Apagada";

        ActualizarAvisoExtra();
    }

    private void PintarAvisoRespaldos(bool bien)
    {
        BordeRespaldos.Background = (Brush)FindResource(bien ? "ExitoSuave" : "RojoSuave");
        BordeRespaldos.BorderBrush = bien ? new SolidColorBrush(Color.FromRgb(0xBF, 0xE6, 0xCD)) : (Brush)FindResource("RojoSuave");
        IconoRespaldos.Foreground = (Brush)FindResource(bien ? "Exito" : "Rojo");
        IconoRespaldos.Text = bien ? "" : "";
    }

    /// <summary>"Hoy 10:00 p. m." o "Mañana 10:00 p. m." según la hora configurada.</summary>
    private static string ProximaCopia(string horaDiaria)
    {
        if (!TimeOnly.TryParse(horaDiaria, CultureInfo.InvariantCulture, out var hora))
            return horaDiaria;
        var ahora = DateTime.Now;
        var hoy = ahora.Date + hora.ToTimeSpan();
        var texto = hora.ToString("h:mm tt", Colombia);
        return hoy > ahora ? "Hoy " + texto : "Mañana " + texto;
    }

    private static string Hace(TimeSpan tiempo) => tiempo switch
    {
        { TotalMinutes: < 1 } => "hace un momento",
        { TotalMinutes: < 2 } => "hace 1 minuto",
        { TotalHours: < 1 } => $"hace {(int)tiempo.TotalMinutes} minutos",
        { TotalHours: < 2 } => "hace 1 hora",
        { TotalDays: < 1 } => $"hace {(int)tiempo.TotalHours} horas",
        { TotalDays: < 2 } => "hace 1 día",
        _ => $"hace {(int)tiempo.TotalDays} días",
    };

    private static string FechaHora(DateTimeOffset fecha) => fecha.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia);

    private void CarpetaExtra_TextChanged(object sender, TextChangedEventArgs e) => ActualizarAvisoExtra();

    /// <summary>El texto de ayuda dentro de la casilla y el aviso amarillo, solo si no hay carpeta extra.</summary>
    private void ActualizarAvisoExtra()
    {
        if (TextoCarpetaExtraVacia is null || AvisoSinExtra is null)
            return;
        var vacia = string.IsNullOrWhiteSpace(CajaCarpetaExtra.Text);
        TextoCarpetaExtraVacia.Visibility = vacia ? Visibility.Visible : Visibility.Collapsed;
        AvisoSinExtra.Visibility = vacia ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>La configuración de copias escrita, o null (con el error mostrado) si algo está mal.</summary>
    private ConfiguracionRespaldosDto? RespaldosDelFormulario()
    {
        if (!int.TryParse(CajaConservar.Text.Trim(), out var conservar))
        {
            IrASeccion(SeccionCopias);
            MostrarError("Escriba cuántas copias guardar (un número, por ejemplo 30).");
            CajaConservar.Focus();
            return null;
        }

        var datos = new ConfiguracionRespaldosDto(CajaCarpetaCopias.Text, CajaCarpetaExtra.Text, CajaHoraCopia.Text, conservar);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            IrASeccion(SeccionCopias);
            MostrarError(string.Join("\n", errores.Values.SelectMany(v => v)));
            return null;
        }
        return datos;
    }

    /// <summary>True si la configuración de copias escrita es distinta de la que tiene el servidor.</summary>
    private bool CambiaronRespaldos() =>
        _respaldosCargados is { } r
        && (CajaCarpetaCopias.Text.Trim() != r.Carpeta
            || CajaCarpetaExtra.Text.Trim() != (r.CarpetaExtra ?? "")
            || CajaHoraCopia.Text.Trim() != r.HoraDiaria
            || CajaConservar.Text.Trim() != r.Conservar.ToString(CultureInfo.InvariantCulture));

    private async void GuardarRespaldos_Click(object sender, RoutedEventArgs e)
    {
        if (RespaldosDelFormulario() is not { } datos)
            return;
        try
        {
            MostrarRespaldos(await _api.GuardarConfiguracionRespaldosAsync(datos));
            MostrarInfo("Configuración de copias guardada.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo guardar la configuración de copias: " + ex.Message);
        }
    }

    private void ExaminarCarpeta_Click(object sender, RoutedEventArgs e) => Examinar(CajaCarpetaCopias, "Carpeta de las copias de seguridad");

    private void ExaminarExtra_Click(object sender, RoutedEventArgs e) =>
        Examinar(CajaCarpetaExtra, "Carpeta extra (USB, OneDrive, Google Drive)");

    private void QuitarExtra_Click(object sender, RoutedEventArgs e) => CajaCarpetaExtra.Clear();

    private void Examinar(TextBox caja, string titulo)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog { Title = titulo };
        if (Directory.Exists(caja.Text.Trim()))
            dialogo.InitialDirectory = caja.Text.Trim();
        if (dialogo.ShowDialog(Window.GetWindow(this)) == true)
            caja.Text = dialogo.FolderName;
    }

    /// <summary>Abre la carpeta en el explorador (solo si esta caja es el PC del servidor, o la carpeta es compartida).</summary>
    private void AbrirCarpeta_Click(object sender, RoutedEventArgs e)
    {
        var carpeta = CajaCarpetaCopias.Text.Trim();
        if (!Directory.Exists(carpeta))
        {
            MostrarError($"La carpeta {carpeta} no está en este computador. Las copias están en el PC del servidor.");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{carpeta}\"") { UseShellExecute = true });
    }

    private async void ActualizarRespaldos_Click(object sender, RoutedEventArgs e) => await CargarRespaldosAsync();

    private async void Respaldo_Click(object sender, RoutedEventArgs e)
    {
        BotonRespaldo.IsEnabled = false;
        MostrarInfo("Sacando la copia de seguridad... (puede tardar un poco)");
        try
        {
            var resultado = await _api.HacerRespaldoAsync();
            if (resultado.Exito)
                MostrarInfo($"Copia guardada: {resultado.Archivo} ({Tamano(resultado.TamanoBytes)})." +
                            (resultado.Aviso is null ? "" : " Aviso: " + resultado.Aviso));
            else
                MostrarError("No se pudo sacar la copia: " + resultado.Mensaje);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo sacar la copia: " + ex.Message);
        }
        finally
        {
            BotonRespaldo.IsEnabled = true;
        }

        // Al recargar se pierde lo escrito en la configuración de copias sin guardar: se conserva.
        var escrito = (CajaCarpetaCopias.Text, CajaCarpetaExtra.Text, CajaHoraCopia.Text, CajaConservar.Text);
        var habiaCambios = CambiaronRespaldos();
        await CargarRespaldosAsync();
        if (habiaCambios)
            (CajaCarpetaCopias.Text, CajaCarpetaExtra.Text, CajaHoraCopia.Text, CajaConservar.Text) = escrito;
    }

    private async void RestaurarCopia_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string nombre } boton)
            return;
        var copia = _respaldosCargados?.Copias.FirstOrDefault(c => c.Nombre == nombre);
        var fecha = copia is null ? nombre : FechaHora(copia.FechaHora);
        var ventana = Window.GetWindow(this)!;

        if (MessageBox.Show(ventana,
                $"¿Volver todo a como estaba el {fecha}?\n\n" +
                "Se pierde lo que se hizo después: ventas, productos, abonos, cierres... de TODAS las cajas.\n" +
                "Antes de restaurar se guarda una copia de cómo está todo ahora, por si se arrepiente.\n\n" +
                "Úselo solo si la información se dañó o se borró por error.",
                "Restaurar copia de seguridad", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        if (MessageBox.Show(ventana,
                "Las demás cajas deben estar sin vender: se les cerrará la sesión.\n\n¿Restaurar ahora?",
                "Confirmar", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        boton.IsEnabled = false;
        MostrarInfo("Restaurando la copia... (primero se guarda una copia de cómo está todo ahora; puede tardar)");
        try
        {
            var resultado = await _api.RestaurarCopiaAsync(nombre);
            if (!resultado.Exito)
            {
                MostrarError(resultado.Mensaje);
                return;
            }
            MessageBox.Show(ventana,
                resultado.Mensaje + "\n\nLa caja se va a cerrar. Ábrala de nuevo (y las demás cajas también) e ingrese otra vez.",
                "Copia restaurada", MessageBoxButton.OK, MessageBoxImage.Information);
            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo restaurar: " + ex.Message);
        }
        finally
        {
            boton.IsEnabled = true;
        }
    }

    private static string Tamano(long bytes) => bytes switch
    {
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", Colombia) + " KB",
        _ => (bytes / 1024.0 / 1024.0).ToString("0.#", Colombia) + " MB",
    };

    // ───────────────────────────── Guardar ─────────────────────────────

    private bool HayCambios()
    {
        if (_negocioCargado is not null && NegocioDelFormulario() != ParaComparar(_negocioCargado))
            return true;
        if (LeerImpresora(out _) is not { } impresora || impresora != _impresoraCargada)
            return true;
        return CambiaronRespaldos();
    }

    private void Cancelar_Click(object sender, RoutedEventArgs e) => Cancelado?.Invoke();

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

    private async Task GuardarAsync()
    {
        if (_ocupado)
            return;
        if (ImpresoraDelFormulario() is not { } impresora)
            return;

        // Los datos del negocio solo se envían si cambiaron (así se puede configurar solo la impresora).
        var negocio = NegocioDelFormulario();
        var cambioNegocio = negocio != ParaComparar(_negocioCargado ?? DatosNegocioDto.Vacio);
        if (cambioNegocio)
        {
            var errores = negocio.Validar();
            if (errores.Count > 0)
            {
                // Lleva a la sección donde está el error: balanza, ajustes del programa (descuento) o datos del negocio.
                var soloBalanza = negocio.FormatoBalanza.Validar().Count == errores.Count;
                var soloDescuento = errores.Keys.All(k => k == nameof(DatosNegocioDto.DescuentoMaximoCajero));
                IrASeccion(soloBalanza ? SeccionBalanza : soloDescuento ? SeccionPrograma : SeccionNegocio);
                MostrarError(string.Join("\n", errores.Values.SelectMany(v => v)));
                return;
            }
        }

        ConfiguracionRespaldosDto? respaldos = null;
        if (CambiaronRespaldos() && (respaldos = RespaldosDelFormulario()) is null)
            return;

        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            if (cambioNegocio)
            {
                _negocioCargado = await _api.GuardarNegocioAsync(negocio);
                _impresion.OlvidarNegocio();
            }
            if (respaldos is not null)
                MostrarRespaldos(await _api.GuardarConfiguracionRespaldosAsync(respaldos));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron guardar los ajustes: " + ex.Message);
            return;
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
        }

        try
        {
            impresora.Guardar();
            _impresion.Recargar();
            _impresoraCargada = impresora;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            IrASeccion(SeccionImpresora);
            MostrarError($"No se pudo guardar la configuración de la impresora en {ConfiguracionImpresora.Ruta}: {ex.Message}");
            return;
        }

        Guardado?.Invoke();
    }

    // ───────────────────────────── Mensajes ─────────────────────────────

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
