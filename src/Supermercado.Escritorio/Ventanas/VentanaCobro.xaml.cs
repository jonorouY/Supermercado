using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Impresion;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Cobro de la venta (tecla F12 en la caja), como tarjeta sobre la caja oscurecida. El cliente puede pagar en efectivo,
/// con tarjeta, Nequi, transferencia, fiado (crédito, a nombre del cliente de la venta) o mezclando varios (pago mixto).
/// A la derecha se ve lo pagado y el cambio o lo que falta.
/// El efectivo empieza con el total escrito (Enter = pagó exacto); vacío o en 0 no se acepta.
/// </summary>
public partial class VentanaCobro : Window
{
    private static readonly decimal[] Billetes = [2_000, 5_000, 10_000, 20_000, 50_000, 100_000];

    private readonly decimal _total;
    private readonly List<FilaPago> _filas = [];
    private readonly List<(Button Boton, decimal Valor)> _billetes = [];
    private readonly Func<ClienteDto?>? _escogerCliente;
    private readonly CuandoImprimir _preferenciaRecibo;
    private TextBlock? _etiquetaCredito;

    /// <summary>Un medio de pago en la ventana: su fila, su casilla de valor y (si no es efectivo ni fiado) la de referencia.</summary>
    private sealed record FilaPago(MetodoPago Metodo, Key? Tecla, Border Fila, TextBox Valor, TextBox? Referencia);

    /// <param name="cliente">El cliente de la venta (a quien se le fía), o null.</param>
    /// <param name="escogerCliente">Abre la lista de clientes si se fía y la venta no tiene cliente.</param>
    /// <param name="subtitulo">"Venta 1 · Caja 1 · juan · 8 artículos".</param>
    /// <param name="hayImpresora">Si esta caja puede imprimir el recibo.</param>
    /// <param name="preferenciaRecibo">Cómo se comporta Enter cuando el foco todavía está en un campo de pago.</param>
    public VentanaCobro(decimal total, ClienteDto? cliente = null, Func<ClienteDto?>? escogerCliente = null,
        string? subtitulo = null, bool hayImpresora = false, CuandoImprimir preferenciaRecibo = CuandoImprimir.Preguntar)
    {
        InitializeComponent();
        _total = total;
        Cliente = cliente;
        _escogerCliente = escogerCliente;
        _preferenciaRecibo = hayImpresora ? preferenciaRecibo : CuandoImprimir.Nunca;
        TextoTotal.Text = total.ToString("C0");
        TextoSubtitulo.Text = subtitulo ?? "";
        BotonConRecibo.IsEnabled = hayImpresora;
        if (!hayImpresora)
            BotonConRecibo.ToolTip = "Configure la impresora de esta caja para emitir un recibo.";
        CrearFilas();
        CrearBilletes();
        MostrarResultado();
    }

    /// <summary>Lo que entregó el cliente con cada medio (en efectivo, lo que entregó antes del cambio).</summary>
    public IReadOnlyList<PagoDto> Pagos { get; private set; } = [];

    /// <summary>El cliente de la venta (puede haberse escogido aquí, al fiar).</summary>
    public ClienteDto? Cliente { get; private set; }

    /// <summary>Si el cajero confirmó el cobro con recibo.</summary>
    public bool Imprimir { get; private set; }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    // ───────────────────────────── Filas ─────────────────────────────

    private void CrearFilas()
    {
        // Efectivo no tiene tecla: es donde empieza el cursor. Los demás: F2, F3, F4, F5.
        Key?[] teclas = [null, Key.F2, Key.F3, Key.F4, Key.F5];
        for (var i = 0; i < MetodosPago.Todos.Count; i++)
        {
            var metodo = MetodosPago.Todos[i];
            var tecla = teclas[i];
            var esEfectivo = metodo == MetodoPago.Efectivo;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Ícono
            var icono = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 14, 0),
                Background = (Brush)FindResource(esEfectivo ? "Acento" : "Chip"),
                Child = new TextBlock
                {
                    Text = Icono(metodo), FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 18,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            grid.Children.Add(icono);

            // Tecla y nombre
            var nombre = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            if (tecla is not null)
                nombre.Children.Add(new Border
                {
                    Style = (Style)FindResource("ChipTecla"), Margin = new Thickness(0, 0, 10, 0),
                    Child = new TextBlock { Text = tecla.ToString(), Style = (Style)FindResource("TextoChip") },
                });
            nombre.Children.Add(new TextBlock { Text = metodo.Nombre(), FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            if (esEfectivo)
                nombre.Children.Add(new TextBlock { Text = "Enter si paga exacto", Style = (Style)FindResource("TextoEtiqueta"), Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            if (metodo == MetodoPago.Credito)
            {
                _etiquetaCredito = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("Acento") };
                nombre.Children.Add(new Border
                {
                    Background = (Brush)FindResource("Oscuro"), CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 2, 9, 3),
                    Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _etiquetaCredito,
                });
            }
            Grid.SetColumn(nombre, 1);
            grid.Children.Add(nombre);

            // Valor
            var valor = new TextBox
            {
                Height = 48, FontSize = esEfectivo ? 22 : 20, FontWeight = FontWeights.Bold, Padding = new Thickness(12, 0, 14, 0),
                HorizontalContentAlignment = HorizontalAlignment.Right,
            };
            if (esEfectivo)
            {
                valor.BorderThickness = new Thickness(2);
                valor.BorderBrush = (Brush)FindResource("Oscuro");
            }
            AutomationProperties.SetName(valor, $"Valor de {metodo.Nombre()}");
            FormatoMonto.AlEditar(valor);
            valor.TextChanged += (_, _) => AlCambiarValor(metodo, valor);
            valor.GotKeyboardFocus += (_, _) => valor.SelectAll();
            var celdaValor = ConPista(valor, "$ 0", derecha: true);
            Grid.SetColumn(celdaValor, 2);
            grid.Children.Add(celdaValor);

            // Referencia (N° de aprobación) para tarjeta, Nequi y transferencia
            TextBox? referencia = null;
            if (metodo is not (MetodoPago.Efectivo or MetodoPago.Credito))
            {
                referencia = new TextBox
                {
                    Height = 48, FontSize = 16, Padding = new Thickness(14, 0, 10, 0), MaxLength = PagoDto.MaximoReferencia,
                };
                AutomationProperties.SetName(referencia, $"Número de aprobación de {metodo.Nombre()}");
                var celdaReferencia = ConPista(referencia, "N° aprobación", derecha: false);
                celdaReferencia.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(celdaReferencia, 3);
                grid.Children.Add(celdaReferencia);
            }

            var fila = new Border
            {
                Child = grid, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("Borde"), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10),
                Background = Brushes.Transparent,
            };
            // La fila donde está el cursor se resalta.
            fila.IsKeyboardFocusWithinChanged += (_, _) =>
            {
                var activa = fila.IsKeyboardFocusWithin;
                fila.BorderBrush = (Brush)FindResource(activa ? "Oscuro" : "Borde");
                fila.BorderThickness = new Thickness(activa ? 2 : 1);
                fila.Padding = activa ? new Thickness(13, 9, 13, 9) : new Thickness(14, 10, 14, 10);
                fila.Background = activa ? (Brush)FindResource("AcentoMuySuave") : Brushes.Transparent;
            };
            // Clic en cualquier parte de la fila: al valor.
            fila.MouseLeftButtonDown += (_, e) =>
            {
                if (e.OriginalSource is not TextBox)
                {
                    valor.Focus();
                    e.Handled = true;
                }
            };
            PanelFilas.Children.Add(fila);
            _filas.Add(new FilaPago(metodo, tecla, fila, valor, referencia));
        }
    }

    private void Tarjeta_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compacta = e.NewSize.Width < 1100 || e.NewSize.Height < 600;
        ColumnaResumen.Width = new GridLength(compacta ? 0 : 420);
        Grid.SetColumnSpan(ZonaPagos, compacta ? 2 : 1);
        Grid.SetRow(ResumenCobro, compacta ? 2 : 1);
        Grid.SetColumn(ResumenCobro, compacta ? 0 : 1);
        Grid.SetColumnSpan(ResumenCobro, compacta ? 2 : 1);
        ResumenCobro.Padding = compacta ? new Thickness(14, 8, 14, 8) : new Thickness(30, 22, 30, 22);
        ResumenCobro.CornerRadius = compacta ? new CornerRadius(0, 0, 22, 22) : new CornerRadius(0, 0, 22, 0);
        CabeceraCobro.Padding = compacta ? new Thickness(16, 8, 16, 8) : new Thickness(28, 18, 28, 18);
        AtajosCobro.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        DesplazarPagos.Padding = compacta ? new Thickness(14, 8, 14, 8) : new Thickness(28, 18, 28, 16);

        ColumnaResultado.Width = new GridLength(compacta ? 1 : 0, GridUnitType.Star);
        FilaDetallePago.Height = compacta ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        DetallePagos.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(CuadroResultado, compacta ? 0 : 2);
        Grid.SetColumn(CuadroResultado, compacta ? 1 : 0);
        CuadroResultado.Margin = compacta ? new Thickness(8, 0, 8, 0) : new Thickness(0, 8, 0, 0);
        CuadroResultado.Padding = compacta ? new Thickness(10, 4, 10, 4) : new Thickness(18, 10, 18, 10);
        TextoTotal.FontSize = compacta ? 30 : 56;
        TextoResultado.FontSize = compacta ? 25 : 40;
        DetalleResultado.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(AccionesCobro, compacta ? 2 : 3);
        Grid.SetColumnSpan(AccionesCobro, compacta ? 2 : 1);
        AccionesCobro.Margin = new Thickness(0, compacta ? 6 : 10, 0, 0);
    }

    private static string Icono(MetodoPago metodo) => metodo switch
    {
        MetodoPago.Efectivo => "",      // billete
        MetodoPago.Tarjeta => "",       // tarjeta
        MetodoPago.Nequi => "",         // celular
        MetodoPago.Transferencia => "", // banco
        _ => "",                        // persona (fiado)
    };

    /// <summary>La casilla con un texto gris de ayuda que se ve mientras está vacía.</summary>
    private Grid ConPista(TextBox caja, string pista, bool derecha)
    {
        var texto = new TextBlock
        {
            Text = pista, FontSize = caja.FontSize - 2, Foreground = (Brush)FindResource("TextoSuave"), Opacity = 0.7,
            IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = derecha ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = derecha ? new Thickness(0, 0, 18, 0) : new Thickness(18, 0, 0, 0),
        };
        caja.TextChanged += (_, _) => texto.Visibility = caja.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var celda = new Grid();
        celda.Children.Add(caja);
        celda.Children.Add(texto);
        return celda;
    }

    /// <summary>Exacto y los billetes redondos que siguen al total (ej. total 39.350: 40.000, 50.000 y 100.000).</summary>
    private void CrearBilletes()
    {
        var sugeridos = Billetes.Select(b => Math.Ceiling(_total / b) * b).Where(v => v > _total).Distinct().Order().Take(3);
        foreach (var valor in sugeridos.Prepend(_total))
        {
            var boton = new Button
            {
                Style = (Style)FindResource("BotonBillete"),
                Content = valor == _total ? "Exacto" : valor.ToString("C0"),
            };
            boton.Click += (_, _) =>
            {
                PonerEfectivo(Numeros.MostrarPrecio(valor), automatico: false);
                Efectivo.Valor.Focus();
                Efectivo.Valor.CaretIndex = Efectivo.Valor.Text.Length;
            };
            PanelBilletes.Children.Add(boton);
            _billetes.Add((boton, valor));
        }
    }

    private FilaPago Efectivo => _filas[0];

    /// <summary>
    /// El efectivo empieza con el total ya escrito y seleccionado: Enter cobra exacto (y se ve qué se cobra),
    /// o el cajero escribe encima lo que entregó el cliente.
    /// </summary>
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PonerEfectivo(Numeros.MostrarPrecio(_total), automatico: true);
        Efectivo.Valor.Focus();
        Efectivo.Valor.SelectAll();
    }

    // True mientras el efectivo tiene el total que se puso solo al abrir (el cajero no lo ha tocado).
    private bool _efectivoAutomatico;
    private bool _ajustandoEfectivo;

    /// <summary>Cambia el efectivo desde el código (no cuenta como algo que escribió el cajero).</summary>
    private void PonerEfectivo(string texto, bool automatico)
    {
        _ajustandoEfectivo = true;
        Efectivo.Valor.Text = texto;
        _ajustandoEfectivo = false;
        _efectivoAutomatico = automatico;
        MostrarResultado();
    }

    /// <summary>
    /// Cuando el cajero escribe en un medio que no es efectivo, el total que se había puesto solo en efectivo se
    /// quita (si no, la pantalla mostraría todo el total como cambio). Lo que el cajero escribió en efectivo
    /// nunca se borra solo.
    /// </summary>
    private void AlCambiarValor(MetodoPago metodo, TextBox caja)
    {
        if (!_ajustandoEfectivo)
        {
            if (metodo == MetodoPago.Efectivo)
                _efectivoAutomatico = false;
            else if (_efectivoAutomatico && caja.Text.Trim().Length > 0)
                PonerEfectivo("", automatico: false);
        }
        MostrarResultado();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                DialogResult = false;
                return;
            case Key.Enter:
                if (AccionesCobro.IsKeyboardFocusWithin)
                    break;

                e.Handled = true;
                if (_preferenciaRecibo == CuandoImprimir.Preguntar)
                    BotonConRecibo.Focus();
                else
                    Cobrar(_preferenciaRecibo == CuandoImprimir.Siempre);
                return;
        }

        // F2..F5: poner en ese medio lo que falta por pagar y pasar a su casilla.
        var fila = _filas.FirstOrDefault(f => f.Tecla == e.Key);
        if (fila is not null)
        {
            e.Handled = true;
            // Si el efectivo sigue con el total que se puso solo al abrir, el cliente no paga en efectivo:
            // se borra para que este medio reciba todo lo que falta.
            if (_efectivoAutomatico)
                PonerEfectivo("", automatico: false);
            var otros = _filas.Where(f => f != fila && f.Metodo != MetodoPago.Efectivo).Sum(f => LeerValor(f) ?? 0);
            var efectivo = LeerValor(Efectivo) ?? 0;
            var falta = Math.Max(0, _total - otros - efectivo);
            fila.Valor.Text = falta > 0 ? Numeros.MostrarPrecio(falta) : "";
            fila.Valor.Focus();
            fila.Valor.SelectAll();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Valor escrito en una casilla: null si está vacía o no es un número.</summary>
    private static decimal? LeerValor(FilaPago fila) =>
        Numeros.IntentarLeerDinero(fila.Valor.Text, out var valor) ? valor : null;

    /// <summary>
    /// Arma la lista de pagos con lo escrito. Devuelve false (y la casilla con el error) si algo no es un número.
    /// Las casillas vacías o en 0 no cuentan: si nada tiene valor, el cobro dirá cuánto falta (nunca se da por
    /// pagado algo que nadie escribió).
    /// </summary>
    private bool LeerPagos(out List<PagoDto> pagos, out TextBox? casillaMala)
    {
        pagos = [];
        casillaMala = null;

        foreach (var fila in _filas)
        {
            if (string.IsNullOrWhiteSpace(fila.Valor.Text))
                continue;
            if (LeerValor(fila) is not { } valor)
            {
                casillaMala = fila.Valor;
                return false;
            }
            if (valor > 0)
                pagos.Add(new PagoDto(fila.Metodo, valor, string.IsNullOrWhiteSpace(fila.Referencia?.Text) ? null : fila.Referencia!.Text.Trim()));
        }
        return true;
    }

    // ───────────────────────────── Resultado ─────────────────────────────

    /// <summary>Si se está fiando: a quién, cuánto debe y cuánto quedaría debiendo (avisa si pasa del cupo).</summary>
    private void MostrarCredito(decimal credito)
    {
        if (_etiquetaCredito is not null)
            _etiquetaCredito.Text = Cliente is { } c ? c.Nombre : "★ pide escoger cliente";

        PanelCredito.Visibility = credito > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (credito <= 0)
            return;

        if (Cliente is not { } cliente)
        {
            TextoCredito.Text = "Para fiar hay que escoger el cliente: al cobrar se abre la lista de clientes.";
            return;
        }

        var quedaria = cliente.Saldo + credito;
        TextoCredito.Text = $"Fiado a {cliente.Nombre}. Debe {cliente.Saldo:C0} y quedaría debiendo {quedaria:C0} " +
                            $"(cupo {cliente.CupoCredito:C0})." +
                            (quedaria > cliente.CupoCredito ? " Pasa del cupo: se pedirá la clave de un administrador." : "");
    }

    private void MostrarResultado()
    {
        TextoError.Text = "";
        MostrarCredito(_filas.Where(f => f.Metodo == MetodoPago.Credito).Sum(f => LeerValor(f) ?? 0));

        // Billete rápido escogido: el que tiene el mismo valor que el efectivo.
        var efectivo = LeerValor(Efectivo);
        foreach (var (boton, valor) in _billetes)
        {
            var escogido = efectivo == valor && !_efectivoAutomatico;
            boton.Background = (Brush)FindResource(escogido ? "Oscuro" : "Chip");
            boton.Foreground = escogido ? Brushes.White : (Brush)FindResource("Texto");
        }

        // Lo pagado con cada medio (derecha).
        ListaPagado.Children.Clear();
        var claro = (Brush)FindResource("TextoClaro");
        foreach (var fila in _filas)
        {
            if (LeerValor(fila) is not { } valor || valor <= 0)
                continue;
            var renglon = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var monto = new TextBlock { Text = valor.ToString("C0"), Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(monto, Dock.Right);
            renglon.Children.Add(monto);
            renglon.Children.Add(new TextBlock { Text = fila.Metodo.Nombre(), Foreground = Brushes.White, FontSize = 17 });
            ListaPagado.Children.Add(renglon);
        }
        if (ListaPagado.Children.Count == 0)
            ListaPagado.Children.Add(new TextBlock { Text = "Todavía no hay pagos escritos.", Foreground = claro, FontSize = 15, Margin = new Thickness(0, 4, 0, 4) });

        if (!LeerPagos(out var pagos, out _))
        {
            TextoPagado.Text = "-";
            TextoFalta.Text = "-";
            TextoFalta.Foreground = claro;
            Resultado("REVISE", "-", "Escriba los valores en números, por ejemplo 50000 o 50.000.", "OscuroHover", "#B9B1A9");
            return;
        }

        var pagado = pagos.Sum(p => p.Valor);
        var falta = CalculadoraPagos.Falta(_total, pagos);
        TextoPagado.Text = pagado.ToString("C0");
        TextoFalta.Text = falta.ToString("C0");
        TextoFalta.Foreground = new SolidColorBrush(falta > 0 ? Color.FromRgb(0xF2, 0x8B, 0x82) : Color.FromRgb(0x6E, 0xE7, 0xA0));

        var resultado = CalculadoraPagos.Calcular(_total, pagos);
        if (resultado.EsValido)
            Resultado("CAMBIO", resultado.Cambio.ToString("C0"),
                resultado.Cambio > 0 ? "Entregar al cliente en efectivo" : "Pago exacto: no hay cambio.", "VerdeCambio", "#9BE3B8");
        else if (falta > 0)
            Resultado("FALTA", falta.ToString("C0"), "Escriba cuánto paga con otro medio (F2 a F5).", "RojoFalta", "#F6B8B0");
        else
            Resultado("REVISE", "Se pasó", resultado.Error ?? "", "RojoFalta", "#F6B8B0");
    }

    private void Resultado(string etiqueta, string valor, string detalle, string fondo, string colorEtiqueta)
    {
        EtiquetaResultado.Text = etiqueta;
        EtiquetaResultado.Foreground = (Brush)new BrushConverter().ConvertFromString(colorEtiqueta)!;
        TextoResultado.Text = valor;
        DetalleResultado.Text = detalle;
        CuadroResultado.Background = (Brush)FindResource(fondo);
    }

    // ───────────────────────────── Cobrar ─────────────────────────────

    private void CobrarConRecibo_Click(object sender, RoutedEventArgs e) => Cobrar(imprimir: true);

    private void CobrarSinRecibo_Click(object sender, RoutedEventArgs e) => Cobrar(imprimir: false);

    private void Volver_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Cobrar(bool imprimir)
    {
        if (!LeerPagos(out var pagos, out var casillaMala))
        {
            Error("Escriba los valores en números, por ejemplo 50000 o 50.000.", casillaMala);
            return;
        }

        if (pagos.Count == 0)
        {
            Error($"Escriba cuánto pagó el cliente (el total es {_total:C0}).", Efectivo.Valor);
            return;
        }

        var resultado = CalculadoraPagos.Calcular(_total, pagos);
        if (!resultado.EsValido)
        {
            Error(resultado.Error!, Efectivo.Valor);
            return;
        }

        // Fiado sin cliente: se abre la lista para escoger quién queda debiendo.
        if (pagos.Any(p => p.MetodoPago == MetodoPago.Credito) && Cliente is null)
        {
            Cliente = _escogerCliente?.Invoke();
            MostrarResultado();
            if (Cliente is null)
            {
                Error("Para fiar hay que escoger el cliente que queda debiendo.", _filas.First(f => f.Metodo == MetodoPago.Credito).Valor);
                return;
            }
        }

        Pagos = pagos;
        Imprimir = imprimir;
        DialogResult = true;
    }

    private void Error(string mensaje, TextBox? casilla)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        casilla?.Focus();
        casilla?.SelectAll();
    }
}
