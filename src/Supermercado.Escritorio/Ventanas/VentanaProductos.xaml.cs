using System.Globalization;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Busca productos por nombre o código (F2 en la caja). Se ve como una tarjeta encima de la caja oscurecida.
/// Al escoger uno con Enter o doble clic, la ventana se cierra y lo devuelve en <see cref="Seleccionado"/>,
/// con la cantidad escrita en <see cref="Cantidad"/>.
/// </summary>
public partial class VentanaProductos : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private string? _ultimaBusqueda;

    /// <param name="subtitulo">Para qué venta se busca, por ejemplo "Venta 1 · Caja 1".</param>
    public VentanaProductos(ClienteApi api, string? subtitulo = null, string? textoInicial = null)
    {
        InitializeComponent();
        _api = api;
        TextoSubtitulo.Text = subtitulo ?? "";
        CajaBusqueda.Text = textoInicial ?? "";
    }

    public ProductoDto? Seleccionado { get; private set; }

    /// <summary>Cuántas unidades (o kilos) agregar del producto escogido.</summary>
    public decimal Cantidad { get; private set; } = 1;

    /// <summary>Cubre la ventana de la caja para que quede oscurecida detrás de la tarjeta.</summary>
    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (Owner is not { } dueno)
        {
            WindowState = WindowState.Maximized;
            return;
        }
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (dueno.WindowState == WindowState.Maximized)
        {
            // Se pone en la pantalla de la caja y se maximiza ahí.
            Left = dueno.RestoreBounds.Left;
            Top = dueno.RestoreBounds.Top;
            Width = Math.Max(dueno.RestoreBounds.Width, 400);
            Height = Math.Max(dueno.RestoreBounds.Height, 300);
            WindowState = WindowState.Maximized;
        }
        else
        {
            Left = dueno.Left;
            Top = dueno.Top;
            Width = dueno.ActualWidth;
            Height = dueno.ActualHeight;
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
        await BuscarAsync();
    }

    // ───────────────────────────── Buscar ─────────────────────────────

    private async Task BuscarAsync()
    {
        var texto = CajaBusqueda.Text;
        _ultimaBusqueda = texto;
        TextoEstado.Text = "Buscando...";
        try
        {
            var productos = await _api.ListarProductosAsync(texto);
            if (texto != _ultimaBusqueda)
                return; // ya se pidió otra búsqueda

            var termino = texto.Trim();
            ListaProductos.ItemsSource = productos.Select(p => new FilaProducto(p, termino)).ToList();
            if (productos.Count > 0)
                ListaProductos.SelectedIndex = 0;
            else
                MostrarSeleccionado(null);

            TextoListaVacia.Text = termino.Length == 0
                ? "No hay productos activos."
                : $"No se encontraron productos con \"{termino}\".\nPruebe con otra palabra o con el código de barras.";
            TextoListaVacia.Visibility = productos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TextoEstado.Text = productos.Count == 1 ? "1 producto" : $"{productos.Count:N0} productos";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            TextoEstado.Text = "No se pudo buscar: " + ex.Message;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                DialogResult = false;
                break;

            // Enter en la búsqueda: busca. Si el texto no cambió desde la última búsqueda, agrega el seleccionado.
            case Key.Enter when CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text != _ultimaBusqueda:
                e.Handled = true;
                _ = BuscarAsync();
                break;

            case Key.Enter:
                e.Handled = true;
                Escoger();
                break;

            // Las flechas mueven la selección de la lista desde cualquier casilla.
            case Key.Down or Key.Up when ListaProductos.Items.Count > 0:
                e.Handled = true;
                var nuevo = ListaProductos.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                ListaProductos.SelectedIndex = Math.Clamp(nuevo, 0, ListaProductos.Items.Count - 1);
                ListaProductos.ScrollIntoView(ListaProductos.SelectedItem);
                break;

            // + y − del teclado numérico cambian la cantidad (no se escriben en la búsqueda).
            case Key.Add:
                e.Handled = true;
                CambiarCantidad(+1);
                break;
            case Key.Subtract:
                e.Handled = true;
                CambiarCantidad(-1);
                break;
        }
    }

    // ───────────────────────────── Cantidad ─────────────────────────────

    private decimal? LeerCantidad()
    {
        var texto = CajaCantidad.Text.Trim().Replace('.', ',');
        return decimal.TryParse(texto, NumberStyles.AllowDecimalPoint, Colombia, out var cantidad) && cantidad > 0
            ? cantidad
            : null;
    }

    private void CambiarCantidad(int paso)
    {
        var actual = LeerCantidad() ?? 1;
        // Con decimales (0,5 kg) se sube o baja de a 1 sin bajar de 1.
        var nueva = Math.Max(1, Math.Floor(actual) + paso);
        CajaCantidad.Text = nueva.ToString("0.###", Colombia);
    }

    private void Menos_Click(object sender, RoutedEventArgs e) => CambiarCantidad(-1);

    private void Mas_Click(object sender, RoutedEventArgs e) => CambiarCantidad(+1);

    // ───────────────────────────── Seleccionado ─────────────────────────────

    private void Lista_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        MostrarSeleccionado((ListaProductos.SelectedItem as FilaProducto)?.Producto);

    private void MostrarSeleccionado(ProductoDto? p)
    {
        PanelSeleccionado.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        TextoSinSeleccion.Visibility = p is null ? Visibility.Visible : Visibility.Collapsed;
        if (p is null)
            return;

        SelNombre.Text = p.Nombre;
        SelCodigo.Text = p.CodigoBarras;
        SelPrecio.Text = p.PrecioVenta.ToString("C0", Colombia);
        SelIva.Text = p.PorcentajeIva == 0 ? "Exento (0 %)" : $"{p.PorcentajeIva:0.##} % incluido";
        SelStock.Text = p.Stock.ToString("0.###", Colombia) + (p.Stock == 1 ? " unidad" : " unidades");
        SelStock.Foreground = (System.Windows.Media.Brush)FindResource(p.StockBajo || p.Stock <= 0 ? "Rojo" : "Texto");
        SelCategoria.Text = string.IsNullOrWhiteSpace(p.Categoria) ? "Sin categoría" : p.Categoria;
    }

    private void Lista_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Escoger();

    private void Agregar_Click(object sender, RoutedEventArgs e) => Escoger();

    private void Escoger()
    {
        if (ListaProductos.SelectedItem is not FilaProducto fila)
            return;
        if (LeerCantidad() is not { } cantidad || cantidad > RegistrarVentaDto.MaximaCantidad)
        {
            SystemSounds.Beep.Play();
            TextoEstado.Text = "Escriba una cantidad válida (por ejemplo 1, 3 o 0,5).";
            CajaCantidad.Focus();
            CajaCantidad.SelectAll();
            return;
        }
        Seleccionado = fila.Producto;
        Cantidad = cantidad;
        DialogResult = true;
    }

    private void Cerrar_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // Clic en lo oscuro (fuera de la tarjeta): cierra. Clic dentro de la tarjeta: no.
    private void Fondo_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DialogResult = false;
    }

    private void Tarjeta_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    // ───────────────────────────── Filas ─────────────────────────────

    /// <summary>Un producto de la lista, con la parte del nombre que coincide con la búsqueda aparte (para resaltarla).</summary>
    public sealed class FilaProducto
    {
        public FilaProducto(ProductoDto producto, string termino)
        {
            Producto = producto;
            var nombre = producto.Nombre;
            var inicio = termino.Length == 0
                ? -1
                : Colombia.CompareInfo.IndexOf(nombre, termino, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
            if (inicio < 0)
            {
                Antes = nombre;
            }
            else
            {
                var largo = Math.Min(termino.Length, nombre.Length - inicio);
                Antes = nombre[..inicio];
                Coincide = nombre.Substring(inicio, largo);
                Despues = nombre[(inicio + largo)..];
            }
        }

        public ProductoDto Producto { get; }
        public string Codigo => Producto.CodigoBarras;
        public string Nombre => Producto.Nombre;
        public string Antes { get; } = "";
        public string Coincide { get; } = "";
        public string Despues { get; } = "";
        public string Precio => Producto.PrecioVenta.ToString("C0", Colombia);
        public string Iva => $"{Producto.PorcentajeIva:0.##} %";
        public string Stock => Producto.Stock.ToString("0.###", Colombia);
        public bool Bajo => Producto.StockBajo || Producto.Stock <= 0;
    }
}
