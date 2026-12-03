using Supermercado.Contratos.Productos;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

/// <summary>Consulta paginada del catálogo y las existencias del servidor.</summary>
public sealed class PaginaProductos : ContentPage
{
    private const int TamanoPagina = 30;

    private readonly Entry _campo = Ui.Campo("Nombre o código de barras");
    private readonly Button _buscar = Ui.BotonPrincipal("Buscar");
    private readonly Switch _stockBajo = new() { OnColor = Ui.AcentoFuerte };
    private readonly Button _anterior = Ui.BotonTexto("Anterior");
    private readonly Button _siguiente = Ui.BotonTexto("Siguiente");
    private readonly Label _numeroPagina = Ui.Etiqueta("", 14, color: Ui.TextoSuave);
    private readonly ActivityIndicator _cargando = new() { Color = Ui.AcentoFuerte, IsVisible = false };
    private readonly ContentView _estado = new() { IsVisible = false };
    private readonly CollectionView _lista = new()
    {
        SelectionMode = SelectionMode.None,
        ItemTemplate = new DataTemplate(() => new FilaProducto()),
    };

    private CancellationTokenSource? _carga;
    private string _consulta = "";
    private int _pagina = 1;
    private bool _haySiguiente;

    public PaginaProductos()
    {
        Title = "Productos";
        BackgroundColor = Ui.Fondo;
        ToolbarItems.Add(Ui.BotonSalir(this));

        _campo.ReturnType = ReturnType.Search;
        _campo.Completed += async (_, _) => await BuscarAsync();
        _buscar.Clicked += async (_, _) => await BuscarAsync();
        _stockBajo.Toggled += async (_, _) => await BuscarAsync();
        _anterior.Clicked += async (_, _) => await CargarAsync(_pagina - 1);
        _siguiente.Clicked += async (_, _) => await CargarAsync(_pagina + 1);
        SemanticProperties.SetDescription(_campo, "Nombre o código de barras del producto");
        SemanticProperties.SetDescription(_stockBajo, "Solo productos con stock bajo");

        var filtro = new HorizontalStackLayout { Spacing = 8 };
        var etiquetaFiltro = Ui.Etiqueta("Solo stock bajo");
        etiquetaFiltro.VerticalOptions = LayoutOptions.Center;
        filtro.Add(etiquetaFiltro);
        filtro.Add(_stockBajo);

        var controles = new VerticalStackLayout { Spacing = 8 };
        controles.Add(_campo);
        controles.Add(_buscar);
        controles.Add(filtro);
        controles.Add(_cargando);
        controles.Add(_estado);

        _numeroPagina.VerticalOptions = LayoutOptions.Center;
        var paginacion = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center };
        paginacion.Add(_anterior);
        paginacion.Add(_numeroPagina);
        paginacion.Add(_siguiente);

        var pagina = new Grid
        {
            Padding = new Thickness(16, 12),
            RowSpacing = 8,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
        };
        pagina.Add(controles, 0, 0);
        pagina.Add(_lista, 0, 1);
        pagina.Add(paginacion, 0, 2);
        Content = pagina;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await CargarAsync(_pagina);
    }

    protected override void OnDisappearing()
    {
        _carga?.Cancel();
        base.OnDisappearing();
    }

    private Task BuscarAsync()
    {
        _campo.Unfocus();
        _consulta = _campo.Text?.Trim() ?? "";
        return CargarAsync(1);
    }

    private async Task CargarAsync(int pagina)
    {
        _carga?.Cancel();
        using var carga = new CancellationTokenSource();
        _carga = carga;
        _pagina = pagina;
        _haySiguiente = false;
        _estado.IsVisible = false;
        _lista.ItemsSource = null;
        _numeroPagina.Text = $"Página {pagina}";
        MostrarCarga(true);

        try
        {
            var productos = await App.Api.ProductosAsync(_consulta, _stockBajo.IsToggled, pagina, TamanoPagina, carga.Token);
            carga.Token.ThrowIfCancellationRequested();
            _lista.ItemsSource = productos;
            if (productos.Count == 0)
            {
                _estado.Content = Ui.Etiqueta(pagina == 1 ? "No se encontraron productos." : "No hay más productos.",
                    color: Ui.TextoSuave);
                _estado.IsVisible = true;
            }
            _haySiguiente = productos.Count == TamanoPagina;
        }
        catch (OperationCanceledException) when (carga.IsCancellationRequested)
        {
        }
        catch (ErrorApiException ex)
        {
            if (carga.IsCancellationRequested || await Ui.SesionVencidaAsync(this, ex))
                return;
            _estado.Content = Ui.Error(ex.Message, () => CargarAsync(pagina));
            _estado.IsVisible = true;
        }
        finally
        {
            if (_carga == carga)
            {
                _carga = null;
                MostrarCarga(false);
            }
        }
    }

    private void MostrarCarga(bool cargando)
    {
        _cargando.IsVisible = _cargando.IsRunning = cargando;
        _campo.IsEnabled = _buscar.IsEnabled = _stockBajo.IsEnabled = !cargando;
        _anterior.IsEnabled = !cargando && _pagina > 1;
        _siguiente.IsEnabled = !cargando && _haySiguiente;
    }

    private sealed class FilaProducto : ContentView
    {
        private readonly Label _nombre = Ui.Etiqueta("", 17, negrita: true);
        private readonly Label _codigo = Ui.Etiqueta("", 14, color: Ui.TextoSuave);
        private readonly Label _precio = Ui.Etiqueta("", negrita: true);
        private readonly Label _existencias = Ui.Etiqueta("");
        private readonly Label _minimo = Ui.Etiqueta("", 14, color: Ui.TextoSuave);
        private readonly Label _aviso = Ui.Etiqueta("Stock bajo", 14, negrita: true, color: Ui.Rojo);

        public FilaProducto()
        {
            var datos = new VerticalStackLayout { Spacing = 3 };
            datos.Add(_nombre);
            datos.Add(_codigo);
            datos.Add(_precio);
            datos.Add(_existencias);
            datos.Add(_minimo);
            datos.Add(_aviso);
            Content = Ui.Tarjeta(datos, 14).Margen(0, 0, 0, 8);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (BindingContext is not ProductoDto producto)
                return;

            _nombre.Text = producto.Nombre;
            _codigo.Text = $"Código {producto.CodigoBarras}";
            var precio = producto.PrecioVenta == decimal.Truncate(producto.PrecioVenta)
                ? Ui.Pesos(producto.PrecioVenta)
                : producto.PrecioVenta.ToString("C2");
            _precio.Text = $"Precio {precio}";
            _existencias.Text = $"Existencias {producto.Stock:0.###}";
            _minimo.Text = $"Mínimo {producto.StockMinimo:0.###}";
            _minimo.IsVisible = producto.StockMinimo > 0;
            _aviso.IsVisible = producto.StockBajo;
        }
    }
}
