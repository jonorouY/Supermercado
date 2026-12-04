using Supermercado.Escritorio.Servicios;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Cambia la cantidad de un producto del carrito (F3 en la caja): escrita, con + y −, o con una cantidad rápida.
/// Muestra el nuevo subtotal y cuánto queda en bodega.
/// </summary>
public partial class VentanaCantidad : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly LineaCarrito _linea;
    private readonly decimal _otrasEnCarrito;
    private readonly bool _porPeso;
    private readonly decimal _paso;

    /// <param name="subtitulo">Por ejemplo "Venta 1 · línea 5".</param>
    /// <param name="otrasEnCarrito">Lo que ya hay del mismo producto en otras líneas de la venta (para el inventario).</param>
    public VentanaCantidad(LineaCarrito linea, string subtitulo, decimal otrasEnCarrito)
    {
        InitializeComponent();
        _linea = linea;
        _otrasEnCarrito = otrasEnCarrito;
        // Los productos de balanza se venden por kilo: las cantidades rápidas son fracciones.
        _porPeso = linea.EsGranel || linea.Cantidad != decimal.Truncate(linea.Cantidad);
        _paso = _porPeso ? 0.25m : 1m;

        TextoSubtitulo.Text = subtitulo;
        TextoProducto.Text = linea.Nombre;
        TextoDetalle.Text = linea.Identificador + (AjustesPrograma.CobraIva ? $" · IVA {linea.PorcentajeIva:0.##} %" : "") + $" · Precio {(_porPeso ? "kilo" : "unidad")} {Pesos(linea.PrecioUnitario)}";
        BloqueInventario.Visibility = linea.Comun is null ? Visibility.Visible : Visibility.Collapsed;
        TextoVale.Text = Pesos(linea.Total);
        TextoRapidas.Text = _porPeso ? "Cantidades rápidas (kilos)" : "Cantidades rápidas";
        AtajoMasMenos.Text = _porPeso ? " sumar o restar un cuarto      " : " sumar o restar uno      ";

        decimal[] rapidas = _porPeso ? [0.25m, 0.5m, 1m, 1.5m, 2m, 3m] : [1m, 2m, 3m, 6m, 12m, 24m];
        foreach (var valor in rapidas)
        {
            var boton = new Button { Style = (Style)FindResource("BotonRapido"), Content = Num(valor), Tag = valor };
            boton.Click += (_, _) => Poner(valor);
            PanelRapidas.Children.Add(boton);
        }

        CajaCantidad.Text = Num(linea.Cantidad);
    }

    public decimal Cantidad { get; private set; }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaCantidad.Focus();
        CajaCantidad.SelectAll();
    }

    private void CajaCantidad_TextChanged(object sender, TextChangedEventArgs e) => Actualizar();

    /// <summary>Subtotal, inventario y la cantidad rápida que coincide.</summary>
    private void Actualizar()
    {
        TextoError.Text = "";
        var valida = Numeros.IntentarLeerCantidad(CajaCantidad.Text, out var cantidad);
        var producto = _linea.Producto;
        if (valida)
        {
            TextoCuenta.Text = $"{Num(cantidad)} × {Pesos(_linea.PrecioUnitario)}";
            TextoSubtotal.Text = Pesos(CalculadoraVenta.ValorSinDescuento(_linea.PrecioUnitario, cantidad));
        }
        else
        {
            TextoCuenta.Text = "Escriba la cantidad";
            TextoSubtotal.Text = "—";
        }

        var unidad = _porPeso ? "kg" : "unidades";
        TextoBodega.Text = $"{Num(producto.Stock)} {unidad}";
        var quedan = producto.Stock - _otrasEnCarrito - (valida ? cantidad : 0);
        TextoQuedan.Text = Num(quedan);
        TextoQuedan.Foreground = (Brush)FindResource(quedan < 0 ? "Rojo" : "Texto");

        foreach (var boton in PanelRapidas.Children.OfType<Button>())
        {
            var escogida = valida && cantidad == (decimal)boton.Tag;
            boton.Background = (Brush)FindResource(escogida ? "Oscuro" : "Chip");
            boton.Foreground = escogida ? Brushes.White : (Brush)FindResource("Texto");
        }
    }

    private void Poner(decimal cantidad)
    {
        CajaCantidad.Text = Num(cantidad);
        CajaCantidad.Focus();
        CajaCantidad.CaretIndex = CajaCantidad.Text.Length;
    }

    private void Sumar(int signo)
    {
        Numeros.IntentarLeerCantidad(CajaCantidad.Text, out var actual);
        var nueva = actual + signo * _paso;
        if (nueva <= 0)
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }
        Poner(nueva);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter: Aceptar(); break;
            case Key.Escape: DialogResult = false; break;
            case Key.Add or Key.OemPlus: Sumar(1); break;
            case Key.Subtract or Key.OemMinus: Sumar(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Menos_Click(object sender, RoutedEventArgs e) => Sumar(-1);

    private void Mas_Click(object sender, RoutedEventArgs e) => Sumar(1);

    private void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Aceptar_Click(object sender, RoutedEventArgs e) => Aceptar();

    private void Aceptar()
    {
        if (!Numeros.IntentarLeerCantidad(CajaCantidad.Text, out var cantidad))
        {
            System.Media.SystemSounds.Beep.Play();
            TextoError.Text = "Escriba una cantidad mayor que cero (máximo 3 decimales).";
            CajaCantidad.Focus();
            CajaCantidad.SelectAll();
            return;
        }
        if (_linea.Comun is not null && cantidad != decimal.Truncate(cantidad))
        {
            TextoError.Text = "El producto común se vende por unidades enteras.";
            return;
        }

        Cantidad = cantidad;
        DialogResult = true;
    }

    private static string Pesos(decimal valor) => "$ " + valor.ToString("N0", Colombia);

    private static string Num(decimal valor) => valor.ToString("0.###", Colombia);
}
