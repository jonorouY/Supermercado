using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Cobro de la venta (tecla F12 en la caja). El cliente puede pagar en efectivo, con tarjeta, Nequi,
/// transferencia, fiado (crédito, a nombre del cliente de la venta) o mezclando varios (pago mixto). Muestra cuánto falta o el cambio.
/// El efectivo empieza con el total escrito (Enter = pagó exacto); vacío o en 0 no se acepta.
/// </summary>
public partial class VentanaCobro : Window
{
    private readonly decimal _total;
    private readonly List<FilaPago> _filas = [];
    private readonly Func<ClienteDto?>? _escogerCliente;

    /// <summary>Un medio de pago en la ventana: su casilla de valor y (si no es efectivo) la de referencia.</summary>
    private sealed record FilaPago(MetodoPago Metodo, Key? Tecla, TextBox Valor, TextBox? Referencia);

    /// <param name="cliente">El cliente de la venta (a quien se le fía), o null.</param>
    /// <param name="escogerCliente">Abre la lista de clientes si se fía y la venta no tiene cliente.</param>
    public VentanaCobro(decimal total, ClienteDto? cliente = null, Func<ClienteDto?>? escogerCliente = null)
    {
        InitializeComponent();
        _total = total;
        Cliente = cliente;
        _escogerCliente = escogerCliente;
        TextoTotal.Text = total.ToString("C0");
        CrearFilas();
        MostrarResultado();
    }

    /// <summary>Lo que entregó el cliente con cada medio (en efectivo, lo que entregó antes del cambio).</summary>
    public IReadOnlyList<PagoDto> Pagos { get; private set; } = [];

    /// <summary>El cliente de la venta (puede haberse escogido aquí, al fiar).</summary>
    public ClienteDto? Cliente { get; private set; }

    private void CrearFilas()
    {
        // Efectivo no tiene tecla: es donde empieza el cursor. Los demás: F2, F3, F4, F5.
        Key?[] teclas = [null, Key.F2, Key.F3, Key.F4, Key.F5];
        for (var i = 0; i < MetodosPago.Todos.Count; i++)
        {
            var metodo = MetodosPago.Todos[i];
            var tecla = teclas[i];
            var fila = TablaPagos.RowDefinitions.Count;
            TablaPagos.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var etiqueta = new TextBlock
            {
                Text = (tecla is null ? "" : $"{tecla}  ") + metodo.Nombre(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 6, 16, 0),
                FontWeight = metodo == MetodoPago.Efectivo ? FontWeights.SemiBold : FontWeights.Normal,
            };
            var valor = new TextBox
            {
                FontSize = metodo == MetodoPago.Efectivo ? 28 : 22,
                Padding = new Thickness(4, 2, 4, 2),
                HorizontalContentAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 6, 0, 0),
            };
            valor.TextChanged += (_, _) => AlCambiarValor(metodo, valor);
            valor.GotKeyboardFocus += (_, _) => valor.SelectAll();

            TextBox? referencia = null;
            if (metodo is not (MetodoPago.Efectivo or MetodoPago.Credito))
            {
                referencia = new TextBox
                {
                    FontSize = 16,
                    Padding = new Thickness(4, 2, 4, 2),
                    Margin = new Thickness(8, 6, 0, 0),
                    MaxLength = PagoDto.MaximoReferencia,
                    VerticalContentAlignment = VerticalAlignment.Center,
                };
                Grid.SetRow(referencia, fila);
                Grid.SetColumn(referencia, 2);
                TablaPagos.Children.Add(referencia);
            }

            Grid.SetRow(etiqueta, fila);
            Grid.SetRow(valor, fila);
            Grid.SetColumn(valor, 1);
            TablaPagos.Children.Add(etiqueta);
            TablaPagos.Children.Add(valor);
            _filas.Add(new FilaPago(metodo, tecla, valor, referencia));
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

    /// <summary>Si se está fiando: a quién, cuánto debe y cuánto quedaría debiendo (avisa si pasa del cupo).</summary>
    private void MostrarCredito(decimal credito)
    {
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
        if (!LeerPagos(out var pagos, out _))
        {
            EtiquetaResultado.Text = "Cambio:";
            TextoResultado.Text = "-";
            TextoResultado.Foreground = Brushes.Gray;
            return;
        }

        var resultado = CalculadoraPagos.Calcular(_total, pagos);
        if (resultado.EsValido)
        {
            EtiquetaResultado.Text = "Cambio:";
            TextoResultado.Text = resultado.Cambio.ToString("C0");
            TextoResultado.Foreground = Brushes.DarkGreen;
        }
        else
        {
            var falta = CalculadoraPagos.Falta(_total, pagos);
            EtiquetaResultado.Text = falta > 0 ? "Falta:" : "Revise:";
            TextoResultado.Text = falta > 0 ? falta.ToString("C0") : "Se pasó";
            TextoResultado.Foreground = Brushes.Firebrick;
        }
    }

    private void Cobrar_Click(object sender, RoutedEventArgs e)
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
