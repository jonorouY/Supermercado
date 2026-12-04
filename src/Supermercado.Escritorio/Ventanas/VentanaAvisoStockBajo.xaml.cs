using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Impresion;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Alerta que ve el administrador al entrar a la caja cuando hay productos en su stock mínimo.
/// "Ver en productos" abre F8 mostrando solo esos productos.
/// </summary>
public partial class VentanaAvisoStockBajo : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");
    private readonly ServicioImpresion? _impresion;
    private readonly (ProductoDto Producto, decimal Cantidad)[] _pedido;
    private UIElement? _fondoDifuminado;
    private readonly BlurEffect _desenfoque = new() { Radius = 4, RenderingBias = RenderingBias.Performance };

    public VentanaAvisoStockBajo(IReadOnlyList<ProductoDto> productos, ServicioImpresion? impresion = null)
    {
        InitializeComponent();
        _impresion = impresion;
        _pedido = productos.Where(p => p.StockBajo).OrderBy(p => p.Stock > 0)
            .ThenBy(p => p.Stock / p.StockMinimo)
            .ThenBy(p => p.Nombre)
            .Select(p => (p, 2 * p.StockMinimo - p.Stock)).ToArray();
        TextoTitulo.Text = _pedido.Length == 1 ? "1 producto por pedir" : $"{_pedido.Length} productos por pedir";
        TextoResumen.Text = _pedido.Length == 1 ? "Llegó al stock mínimo." : "Llegaron al stock mínimo.";
        var agotados = _pedido.Count(item => item.Producto.Stock <= 0);
        TextoAgotados.Text = agotados switch
        {
            0 => "",
            1 => "  1 producto agotado.",
            _ => $"  {agotados} productos agotados.",
        };
        TablaProductos.ItemsSource = _pedido.Select(item => new
        {
            item.Producto.Nombre,
            Codigo = item.Producto.CodigoBarras,
            Stock = item.Producto.Stock.ToString("#,0.###", Colombia),
            Estado = item.Producto.Stock <= 0 ? "AGOTADO" : "",
            Minimo = item.Producto.StockMinimo.ToString("#,0.###", Colombia),
            Pedido = "+" + item.Cantidad.ToString("#,0.###", Colombia),
            Proveedor = item.Producto.Proveedor ?? "Sin proveedor",
            VentaDiaria = RitmoVenta(item.Producto),
        }).ToList();
        BotonImprimir.IsEnabled = _impresion?.Configuracion.HayImpresora == true;
        BotonImprimir.ToolTip = BotonImprimir.IsEnabled ? "Imprimir (F5)" : "Configure la impresora de esta caja en Ajustes.";
        if (!BotonImprimir.IsEnabled)
            AtajoImprimir.Text = DetalleImprimir.Text = "";
    }

    private static string RitmoVenta(ProductoDto producto)
    {
        if (producto.VentaDiaria is not { } promedio)
            return "—";
        var cantidad = promedio is > 0 and < 0.001m ? "<0,001" : promedio.ToString("#,0.###", Colombia);
        return cantidad + (producto.EsGranel ? " kg/día" : " u/día");
    }

    /// <summary>True si eligió ver la lista en Administrar productos.</summary>
    public bool VerEnProductos { get; private set; }
    public bool OmitirPorHoy => OmitirHoy.IsChecked == true;

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private void AreaAviso_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var anchoDisponible = Math.Max(0, e.NewSize.Width - 36);
        var altoDisponible = Math.Max(0, e.NewSize.Height - 30);
        var ancho = Math.Min(1240, Math.Min(anchoDisponible, Math.Max(800, e.NewSize.Width * 0.69)));
        var altoPorFilas = 320 + Math.Max(1, _pedido.Length) * 100;
        var alto = Math.Min(720, Math.Min(altoDisponible, Math.Min(altoPorFilas, Math.Max(390, e.NewSize.Height * 0.7))));
        TarjetaAviso.Width = ancho;
        TarjetaAviso.Height = alto;
        var compacta = ancho < 720;
        DockPanel.SetDock(OmitirHoy, compacta ? Dock.Top : Dock.Left);
        BotonCerrarAbajo.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TablaProductos_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var anchoFijo = TablaProductos.Columns.Where(c => c != ColumnaProducto && c != ColumnaProveedor).Sum(c => c.Width.Value);
        var minimo = ColumnaProducto.MinWidth + ColumnaProveedor.MinWidth;
        var disponible = Math.Max(minimo, e.NewSize.Width - anchoFijo - SystemParameters.VerticalScrollBarWidth);
        var anchoProducto = Math.Clamp(disponible * 0.58, ColumnaProducto.MinWidth, disponible - ColumnaProveedor.MinWidth);
        ColumnaProducto.Width = anchoProducto;
        ColumnaProveedor.Width = disponible - anchoProducto;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (Owner?.Content is UIElement { Effect: null } fondo)
        {
            _fondoDifuminado = fondo;
            fondo.SetCurrentValue(UIElement.EffectProperty, _desenfoque);
        }
        SystemSounds.Exclamation.Play();
        if (TablaProductos.Items.Count > 0)
            TablaProductos.SelectedIndex = 0;
        BotonVer.Focus();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_fondoDifuminado is { } fondo && ReferenceEquals(fondo.Effect, _desenfoque))
            fondo.SetCurrentValue(UIElement.EffectProperty, null);
        base.OnClosed(e);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                DialogResult = false;
                break;
            case Key.F5 when BotonImprimir.IsEnabled:
                Imprimir_Click(BotonImprimir, new RoutedEventArgs());
                break;
            case Key.Up or Key.Down when TablaProductos.Items.Count > 0 && !TablaProductos.IsKeyboardFocusWithin:
                TablaProductos.Focus();
                var anterior = TablaProductos.SelectedIndex;
                var siguiente = anterior + (e.Key == Key.Down ? 1 : -1);
                TablaProductos.SelectedIndex = Math.Clamp(siguiente, 0, TablaProductos.Items.Count - 1);
                TablaProductos.ScrollIntoView(TablaProductos.SelectedItem);
                break;
            case Key.Enter when TablaProductos.IsKeyboardFocusWithin:
                Ver_Click(BotonVer, new RoutedEventArgs());
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private async void Imprimir_Click(object sender, RoutedEventArgs e)
    {
        if (_impresion is null || !BotonImprimir.IsEnabled)
            return;

        BotonImprimir.IsEnabled = false;
        EstadoImpresion.Visibility = Visibility.Collapsed;
        try
        {
            await _impresion.ImprimirListaPedidoAsync(_pedido);
            EstadoImpresion.Text = "Lista enviada a la impresora.";
            EstadoImpresion.Foreground = (Brush)FindResource("Exito");
        }
        catch (InvalidOperationException ex)
        {
            EstadoImpresion.Text = ex.Message;
            EstadoImpresion.Foreground = (Brush)FindResource("Rojo");
        }
        finally
        {
            EstadoImpresion.Visibility = Visibility.Visible;
            BotonImprimir.IsEnabled = true;
        }
    }

    private void Ver_Click(object sender, RoutedEventArgs e)
    {
        VerEnProductos = true;
        DialogResult = true;
    }

    private void Cerrar_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
