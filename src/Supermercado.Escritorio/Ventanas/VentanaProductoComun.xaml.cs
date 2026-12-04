using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

public partial class VentanaProductoComun : Window
{
    private readonly bool _cobraIva;
    private bool _listo;
    private decimal _tasa;
    public ProductoComunDto? Producto { get; private set; }
    public decimal Unidades { get; private set; }

    public VentanaProductoComun(bool cobraIva, IReadOnlyList<ProductoComunDto> recientes)
    {
        _cobraIva = cobraIva;
        InitializeComponent();
        FormatoMonto.AlEditar(Precio);
        PanelIva.Visibility = cobraIva ? Visibility.Visible : Visibility.Collapsed;
        EtiquetaPrecio.Text = cobraIva ? "Precio con IVA" : "Precio";
        PanelRecientes.Visibility = recientes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var ficha in recientes)
        {
            var boton = new Button { Content = $"{ficha.Nombre} · {ficha.Precio:C0}", Margin = new Thickness(0, 0, 5, 5), Padding = new Thickness(9, 5, 9, 5) };
            boton.Click += (_, _) => Cargar(ficha);
            Recientes.Children.Add(boton);
        }
        _listo = true;
        Actualizar();
    }

    private void Cargar(ProductoComunDto ficha)
    {
        Descripcion.Text = ficha.Descripcion ?? "";
        Precio.Text = Numeros.MostrarPrecio(ficha.Precio);
        Cantidad.Text = "1";
        var opcion = !_cobraIva ? IvaCero : ficha.PorcentajeIva switch { 5m => IvaCinco, 19m => IvaDiecinueve, _ => IvaCero };
        opcion.IsChecked = true;
        Precio.Focus();
        Precio.SelectAll();
        Actualizar();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);
    private void Window_Loaded(object sender, RoutedEventArgs e) => Precio.Focus();
    private void Valor_Cambio(object sender, TextChangedEventArgs e) => Actualizar();

    private void Iva_Checked(object sender, RoutedEventArgs e)
    {
        _tasa = decimal.Parse((string)((RadioButton)sender).Tag, CultureInfo.InvariantCulture);
        Actualizar();
    }

    private bool Leer(out ProductoComunDto producto, out decimal cantidad, out string mensaje)
    {
        Numeros.IntentarLeerPrecio(Precio.Text, out var precio);
        producto = new ProductoComunDto(Descripcion.Text.Trim(), precio, _cobraIva ? _tasa : 0m);
        if (!Numeros.IntentarLeerCantidad(Cantidad.Text, out cantidad))
        {
            mensaje = $"Escribe una cantidad entre 1 y {RegistrarVentaDto.MaximaCantidad:N0}.";
            return false;
        }
        mensaje = producto.Revisar(cantidad) ?? "";
        if (mensaje.Length == 0 && producto.Precio * cantidad > RegistrarVentaDto.MaximoDinero)
            mensaje = $"El valor de la línea no puede superar {RegistrarVentaDto.MaximoDinero:C0}.";
        return mensaje.Length == 0;
    }

    private void Actualizar()
    {
        if (!_listo)
            return;
        Error.Text = "";
        Agregar.IsEnabled = Leer(out var producto, out var cantidad, out _);
        if (Agregar.IsEnabled)
        {
            var calculo = CalculadoraVenta.CalcularLinea(producto.Precio, cantidad, producto.PorcentajeIva);
            Resumen.Text = $"{cantidad:0} × {producto.Precio:C0}" + (_cobraIva ? $" · IVA incluido {calculo.Iva:C0}" : "");
            Total.Text = calculo.Total.ToString("C0");
        }
        else
        {
            Resumen.Text = "Escribe el precio y la cantidad.";
            Total.Text = "—";
        }
    }

    private void CambiarCantidad(int cambio)
    {
        if (!Numeros.IntentarLeerCantidad(Cantidad.Text, out var cantidad) || cantidad != decimal.Truncate(cantidad))
            cantidad = 1;
        Cantidad.Text = Numeros.MostrarCantidad(Math.Clamp(cantidad + cambio, 1, RegistrarVentaDto.MaximaCantidad));
    }

    private void Menos_Click(object sender, RoutedEventArgs e) => CambiarCantidad(-1);
    private void Mas_Click(object sender, RoutedEventArgs e) => CambiarCantidad(1);
    private void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Agregar_Click(object sender, RoutedEventArgs e) => Aceptar();

    private void Ventana_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
        else if (e.Key == Key.Enter && (Keyboard.FocusedElement is not Button boton || boton == Agregar))
        {
            e.Handled = true;
            Aceptar();
        }
    }

    private void Aceptar()
    {
        if (!Leer(out var producto, out var cantidad, out var error))
        {
            Error.Text = error;
            return;
        }
        Producto = producto;
        Unidades = cantidad;
        DialogResult = true;
    }
}
