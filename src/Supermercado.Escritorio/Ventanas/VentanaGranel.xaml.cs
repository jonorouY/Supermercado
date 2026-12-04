using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

public partial class VentanaGranel : Window
{
    private readonly ClienteApi _api;
    private readonly FormatoBalanza _formato;
    private CancellationTokenSource? _busqueda;
    private bool _listaConProductoFijo;
    private bool _leyendo;

    public ProductoDto? Seleccionado { get; private set; }
    public decimal Peso { get; private set; }

    public VentanaGranel(ClienteApi api, FormatoBalanza formato, string venta, ProductoDto? producto = null)
    {
        _api = api;
        _formato = formato;
        InitializeComponent();
        FormatoMonto.AlEditar(Medida, () => PorPeso.IsChecked != true);
        Subtitulo.Text = venta;
        if (producto is not null)
        {
            _listaConProductoFijo = true;
            Productos.ItemsSource = new[] { producto };
            Productos.SelectedIndex = 0;
        }
        Actualizar();
        Closed += (_, _) => _busqueda?.Cancel();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_listaConProductoFijo)
        {
            Medida.Focus();
            return;
        }
        Buscar.Focus();
        await ConsultarAsync(false);
    }

    private async void Buscar_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            _listaConProductoFijo = false;
            await ConsultarAsync(true);
        }
    }

    private async Task ConsultarAsync(bool esperar)
    {
        _busqueda?.Cancel();
        using var consulta = new CancellationTokenSource();
        _busqueda = consulta;
        EstadoBusqueda.Text = "Buscando…";
        Productos.ItemsSource = null;
        try
        {
            if (esperar)
                await Task.Delay(220, consulta.Token);
            var encontrados = await _api.ListarProductosAsync(Buscar.Text, ct: consulta.Token, soloGranel: true);
            consulta.Token.ThrowIfCancellationRequested();
            var productos = encontrados.Where(p => p.Activo && p.PrecioVenta > 0 && (p.EsGranel || p.CodigoBalanza is not null)).ToArray();
            Productos.ItemsSource = productos;
            Productos.SelectedIndex = productos.Length == 0 ? -1 : 0;
            EstadoBusqueda.Text = productos.Length > 0 ? "Productos con precio por kg" : "No hay productos a granel para esta búsqueda.";
        }
        catch (OperationCanceledException) when (consulta.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!consulta.IsCancellationRequested)
                EstadoBusqueda.Text = ex.Message;
        }
        finally
        {
            if (_busqueda == consulta)
                _busqueda = null;
        }
    }

    private async Task UsarBusquedaAsync()
    {
        var lectura = CodigoBalanza.Interpretar(Buscar.Text, _formato, out var problema);
        if (problema is not null)
        {
            Error.Text = problema;
            return;
        }
        if (lectura is not null)
        {
            _busqueda?.Cancel();
            var codigo = Buscar.Text;
            try
            {
                var producto = await _api.ObtenerPorCodigoBalanzaAsync(lectura.CodigoProducto);
                if (!IsVisible || codigo != Buscar.Text)
                    return;
                if (producto is not { Activo: true, PrecioVenta: > 0 })
                {
                    Error.Text = "El código de báscula no está asociado a un producto activo con precio.";
                    return;
                }
                Productos.ItemsSource = new[] { producto };
                Productos.SelectedIndex = 0;
                PorPeso.IsChecked = true;
                RestarTara.IsChecked = false;
                Medida.Text = Numeros.MostrarCantidad(lectura.Peso);
                EstadoBusqueda.Text = "Peso leído de la etiqueta.";
                Agregar.Focus();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                Error.Text = ex.Message;
            }
        }
        else if (Productos.SelectedItem is not null)
        {
            Medida.Focus();
            Medida.SelectAll();
        }
        else
        {
            await ConsultarAsync(false);
        }
    }

    private void Productos_SelectionChanged(object sender, SelectionChangedEventArgs e) => Actualizar();
    private void Productos_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Productos.SelectedItem is not null)
            Medida.Focus();
    }

    private void Modo_Checked(object sender, RoutedEventArgs e)
    {
        if (Medida is null)
            return;
        _leyendo = false;
        Medida.Clear();
        Actualizar();
    }

    private void Calculo_Cambio(object sender, RoutedEventArgs e) => Actualizar();

    private bool Calcular(out decimal peso, out string error)
    {
        peso = 0;
        error = "Escoge un producto.";
        if (Productos.SelectedItem is not ProductoDto producto)
            return false;
        if (PorPeso.IsChecked == true)
        {
            error = "Escribe un peso mayor que cero con hasta tres decimales.";
            var texto = Medida.Text.Trim();
            if (texto.EndsWith("kg", StringComparison.OrdinalIgnoreCase))
                texto = texto[..^2].Trim();
            if (!Numeros.IntentarLeerCantidad(texto, out peso))
                return false;
            if (RestarTara.IsChecked == true)
            {
                error = "La tara debe ser menor que el peso.";
                if (!Numeros.IntentarLeerStock(Tara.Text, out var tara) || tara < 0 || tara >= peso)
                    return false;
                peso -= tara;
            }
        }
        else
        {
            error = "Escribe un importe válido en pesos.";
            if (!Numeros.IntentarLeerPrecio(Medida.Text, out var valor) || valor <= 0 || valor > RegistrarVentaDto.MaximoDinero)
                return false;
            peso = Math.Round(valor / producto.PrecioVenta, 3, MidpointRounding.AwayFromZero);
        }
        error = "El peso o el valor calculado está fuera del rango de venta.";
        return peso > 0 && peso <= RegistrarVentaDto.MaximaCantidad
            && CalculadoraVenta.ValorSinDescuento(producto.PrecioVenta, peso) is > 0 and <= RegistrarVentaDto.MaximoDinero;
    }

    private void Actualizar()
    {
        if (Agregar is null)
            return;
        var porPeso = PorPeso.IsChecked == true;
        EtiquetaMedida.Text = porPeso ? "PESO (KG)" : "VALOR EN PESOS";
        PanelTara.Visibility = porPeso ? Visibility.Visible : Visibility.Collapsed;
        Error.Text = "";
        Agregar.IsEnabled = Calcular(out var peso, out _);
        if (Agregar.IsEnabled && Productos.SelectedItem is ProductoDto producto)
        {
            Desglose.Text = $"{producto.Nombre}\n{peso:0.###} kg × {producto.PrecioVenta:C0} /kg";
            Total.Text = CalculadoraVenta.ValorSinDescuento(producto.PrecioVenta, peso).ToString("C0");
        }
        else
        {
            Desglose.Text = "Escoge un producto y completa la medida.";
            Total.Text = "—";
        }
    }

    private void IniciarLectura()
    {
        PorPeso.IsChecked = true;
        _leyendo = true;
        Medida.Focus();
        Medida.SelectAll();
        Error.Text = "Coloca el producto en la báscula y envía el peso con su tecla de impresión o envío.";
    }

    private async void Ventana_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
        else if (e.Key == Key.F2) { e.Handled = true; IniciarLectura(); }
        else if (Buscar.IsKeyboardFocusWithin && e.Key is Key.Up or Key.Down && Productos.Items.Count > 0)
        {
            e.Handled = true;
            Productos.SelectedIndex = Math.Clamp(Productos.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Productos.Items.Count - 1);
            Productos.ScrollIntoView(Productos.SelectedItem);
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (Buscar.IsKeyboardFocusWithin)
                await UsarBusquedaAsync();
            else if (_leyendo && Medida.IsKeyboardFocusWithin)
            {
                if (Calcular(out _, out var error)) { _leyendo = false; Agregar.Focus(); }
                else Error.Text = error;
            }
            else if (Keyboard.FocusedElement is not Button boton || boton == Agregar)
                Aceptar();
            else
                e.Handled = false;
        }
    }

    private void Aceptar()
    {
        if (!Calcular(out var peso, out var mensaje))
        {
            Error.Text = mensaje;
            return;
        }
        Seleccionado = (ProductoDto)Productos.SelectedItem;
        Peso = peso;
        DialogResult = true;
    }

    private void LeerBascula_Click(object sender, RoutedEventArgs e) => IniciarLectura();
    private void Agregar_Click(object sender, RoutedEventArgs e) => Aceptar();
    private void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
