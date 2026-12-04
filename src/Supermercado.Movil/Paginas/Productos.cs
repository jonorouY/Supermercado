using Microsoft.Maui.Layouts;
using Supermercado.Contratos.Productos;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

public sealed class PaginaProductos : ContentPage
{
    private const int TamanoPagina = 30;

    private readonly Grid _pantalla = new();
    private readonly Entry _campo = Ui.Campo("Nombre o código de barras");
    private readonly Button _escanear = Ui.BotonPrincipal("");
    private readonly Button _limpiar = Ui.BotonTexto("×");
    private readonly Button _todos = Ui.Pastilla("Todos");
    private readonly Button _bajos = Ui.Pastilla("Stock bajo");
    private readonly Button _anterior = Ui.BotonTexto("Anterior");
    private readonly Button _siguiente = Ui.BotonTexto("Siguiente");
    private readonly Label _numeroPagina = Ui.Etiqueta("", 13, color: Ui.TextoSuave);
    private readonly ActivityIndicator _cargando = new() { Color = Ui.AcentoFuerte, IsVisible = false };
    private readonly ContentView _estado = new() { IsVisible = false };
    private readonly Label _aviso = Ui.Etiqueta("", 13, negrita: true, color: Color.FromArgb("#17643E"));
    private readonly CollectionView _lista = new();
    private readonly RefreshView _refrescar;
    private readonly BarraMovil _barra;
    private readonly HorizontalStackLayout _paginacion;
    private readonly bool _puedeEditar;

    private CancellationTokenSource? _carga;
    private string? _codigoLeido;
    private int _pagina = 1;
    private bool _soloBajos;
    private bool _haySiguiente;
    private bool _poniendoCodigo;
    private bool _abriendoFicha;

    public PaginaProductos()
    {
        Title = "Productos";
        BackgroundColor = Ui.Fondo;

        var usuario = App.Api.Usuario;
        _puedeEditar = usuario is not null && AccesoMovil.PuedeEditarProductos(usuario);

        _lista.ItemTemplate = new DataTemplate(() => new FilaProducto(_puedeEditar));
        _lista.SelectionMode = _puedeEditar ? SelectionMode.Single : SelectionMode.None;
        _lista.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not ProductoDto producto)
                return;
            _lista.SelectedItem = null;
            await AbrirFichaAsync(new PaginaEditarProducto(producto, actualizado => AlGuardar(producto, actualizado)));
        };

        _campo.ReturnType = ReturnType.Search;
        _campo.FontSize = 15;
        _campo.HandlerChanged += (_, _) =>
        {
            if (_campo.Handler?.PlatformView is Android.Widget.EditText entrada)
                entrada.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
        };
        _campo.Completed += async (_, _) =>
        {
            _campo.Unfocus();
            await CargarAsync(1);
        };
        _campo.TextChanged += async (_, e) =>
        {
            _limpiar.IsVisible = !string.IsNullOrEmpty(e.NewTextValue);
            if (_poniendoCodigo || Window is null)
                return;
            _codigoLeido = null;
            MostrarAviso("");
            await CargarAsync(1, esperarEscritura: true);
        };
        _limpiar.IsVisible = false;
        _limpiar.WidthRequest = 40;
        _limpiar.MinimumHeightRequest = 44;
        _limpiar.TextColor = Ui.TextoSuave;
        SemanticProperties.SetDescription(_limpiar, "Limpiar búsqueda");
        _limpiar.Clicked += (_, _) => _campo.Text = "";
        _escanear.HeightRequest = 44;
        _escanear.WidthRequest = 44;
        _escanear.Padding = 0;
        _escanear.ImageSource = "escanear_codigo.png";
        _escanear.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(_escanear, "Escanear código de barras con la cámara");
        _escanear.Clicked += async (_, _) => await EscanearAsync();

        _todos.Clicked += async (_, _) => await CambiarFiltroAsync(false);
        _bajos.Clicked += async (_, _) => await CambiarFiltroAsync(true);
        _anterior.Clicked += async (_, _) => await CargarAsync(_pagina - 1);
        _siguiente.Clicked += async (_, _) => await CargarAsync(_pagina + 1);
        _numeroPagina.VerticalOptions = LayoutOptions.Center;
        _paginacion = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Center,
            Children = { _anterior, _numeroPagina, _siguiente },
        };
        var filtros = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        filtros.Add(new HorizontalStackLayout { Spacing = 6, Children = { _todos, _bajos } }, 0);
        if (_puedeEditar)
        {
            var nuevo = Ui.Pastilla("+ Nuevo");
            Ui.Marcar(nuevo, false);
            nuevo.MinimumHeightRequest = 44;
            SemanticProperties.SetDescription(nuevo, "Crear un nuevo producto");
            nuevo.Clicked += async (_, _) => await AbrirNuevoAsync();
            filtros.Add(nuevo, 1);
        }
        var controles = new VerticalStackLayout
        {
            Spacing = 8,
            Children = { Buscador(), filtros, Aviso(), _cargando, _estado },
        };
        var pagina = new Grid
        {
            Padding = new Thickness(14, 10, 14, 4),
            RowSpacing = 8,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
        };
        pagina.Add(controles, 0, 0);
        _refrescar = new RefreshView { Content = _lista, RefreshColor = Ui.AcentoFuerte };
        _refrescar.Refreshing += async (_, _) => await CargarAsync(_pagina);
        pagina.Add(_refrescar, 0, 1);
        pagina.Add(_paginacion, 0, 2);
        _barra = new BarraMovil(this, _pantalla, pagina, () => CargarAsync(_pagina),
            usuario is not null && AccesoMovil.PuedeRecibirMercancia(usuario) ? () => AbrirFichaAsync(new PaginaRecepcion()) : null);
        Content = _pantalla;
        MarcarFiltro();
        MostrarAviso("");
        MostrarCarga(false);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        BarraMovil.AjustarBarraDeEstado(true);
        await CargarAsync(_pagina);
    }

    protected override void OnDisappearing()
    {
        _carga?.Cancel();
        EscanerCodigos.CerrarEn(_pantalla);
        _barra.CerrarMenu();
        BarraMovil.AjustarBarraDeEstado(false);
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() =>
        EscanerCodigos.CerrarEn(_pantalla) || _barra.CerrarMenu() || base.OnBackButtonPressed();

    private Border Buscador()
    {
        var fila = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        fila.Add(new Image { Source = "buscar_producto.png", WidthRequest = 18, Margin = new Thickness(4, 0, 5, 0) }, 0);
        fila.Add(_campo, 1);
        fila.Add(_limpiar, 2);
        fila.Add(_escanear, 3);
        var borde = Ui.Tarjeta(fila, 4);
        borde.Padding = new Thickness(8, 1, 5, 1);
        return borde;
    }

    private View Aviso()
    {
        var borde = Ui.Tarjeta(_aviso, 10);
        borde.BackgroundColor = Color.FromArgb("#E4F7EC");
        _aviso.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Label.Text))
                borde.IsVisible = _aviso.Text.Length != 0;
        };
        borde.IsVisible = false;
        return borde;
    }

    private async Task AbrirFichaAsync(Page pagina)
    {
        if (_abriendoFicha)
            return;
        _abriendoFicha = true;
        try { await Navigation.PushAsync(pagina); }
        finally { _abriendoFicha = false; }
    }

    private Task AbrirNuevoAsync(string? codigo = null) =>
        AbrirFichaAsync(new PaginaEditarProducto(null, producto =>
        {
            _soloBajos = false;
            MarcarFiltro();
            PonerCodigo(producto.CodigoBarras);
            MostrarAviso("Producto creado");
        }, codigo));

    private async Task EscanearAsync()
    {
        _escanear.IsEnabled = false;
        try
        {
            var codigo = await EscanerCodigos.LeerAsync(this, _pantalla, _campo);
            if (codigo is null)
                return;
            _soloBajos = false;
            MarcarFiltro();
            PonerCodigo(codigo);
            MostrarAviso("Código leído");
            await CargarAsync(1);
        }
        finally
        {
            _escanear.IsEnabled = true;
        }
    }

    private void PonerCodigo(string codigo)
    {
        _codigoLeido = codigo;
        _poniendoCodigo = true;
        _campo.Text = codigo;
        _poniendoCodigo = false;
        _pagina = 1;
    }

    private void AlGuardar(ProductoDto anterior, ProductoDto actualizado)
    {
        if (_codigoLeido == anterior.CodigoBarras)
            PonerCodigo(actualizado.CodigoBarras);
        MostrarAviso("Cambios guardados");
    }

    private async Task CambiarFiltroAsync(bool bajos)
    {
        if (_soloBajos == bajos)
            return;
        _soloBajos = bajos;
        MarcarFiltro();
        await CargarAsync(1);
    }

    private void MarcarFiltro()
    {
        Ui.Marcar(_todos, !_soloBajos);
        Ui.Marcar(_bajos, _soloBajos);
    }

    private void MostrarAviso(string texto) => _aviso.Text = texto;

    private async Task CargarAsync(int pagina, bool esperarEscritura = false)
    {
        _carga?.Cancel();
        using var carga = new CancellationTokenSource();
        _carga = carga;
        _pagina = pagina;
        _haySiguiente = false;
        _estado.IsVisible = false;
        _numeroPagina.Text = $"Página {pagina}";
        MostrarCarga(true);

        try
        {
            if (esperarEscritura)
                await Task.Delay(300, carga.Token);

            IReadOnlyList<ProductoDto> productos;
            string? codigoPorCrear = null;
            if (_codigoLeido is { } codigo)
            {
                var exacto = await App.Api.ProductoPorCodigoAsync(codigo, carga.Token);
                productos = exacto is { Activo: true } && (!_soloBajos || exacto.StockBajo) ? [exacto] : [];
                if (exacto is null)
                    codigoPorCrear = codigo;
            }
            else
            {
                productos = await App.Api.ProductosAsync(_campo.Text ?? "", _soloBajos, pagina, TamanoPagina, carga.Token);
            }
            carga.Token.ThrowIfCancellationRequested();
            _barra.Actualizado();
            _lista.ItemsSource = productos;
            if (productos.Count == 0)
            {
                var texto = _codigoLeido is { } leido && !_soloBajos ? $"No se encontró un producto activo con el código {leido}."
                    : pagina > 1 ? "No hay más productos."
                    : _soloBajos ? "No hay productos con stock bajo para esta búsqueda."
                    : "No se encontraron productos.";
                var mensaje = Ui.Etiqueta(texto, color: Ui.TextoSuave).Margen(2, 4, 2, 8);
                _estado.Content = mensaje;
                if (_puedeEditar && codigoPorCrear is { } codigoNuevo && !_soloBajos)
                {
                    var crear = Ui.BotonPrincipal("Crear con este código");
                    crear.Clicked += async (_, _) => await AbrirNuevoAsync(codigoNuevo);
                    _estado.Content = Ui.Tarjeta(new VerticalStackLayout { Children = { mensaje, crear } }, 10);
                }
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
            _barra.RegistrarError(ex);
            _lista.ItemsSource = null;
            _estado.Content = Ui.Error(ex.Message, () => CargarAsync(pagina));
            _estado.IsVisible = true;
        }
        finally
        {
            if (_carga == carga)
            {
                _carga = null;
                _refrescar.IsRefreshing = false;
                MostrarCarga(false);
            }
        }
    }

    private void MostrarCarga(bool cargando)
    {
        _cargando.IsVisible = _cargando.IsRunning = cargando;
        _lista.IsEnabled = !cargando;
        _paginacion.IsVisible = _pagina > 1 || _haySiguiente;
        _anterior.IsEnabled = !cargando && _pagina > 1;
        _siguiente.IsEnabled = !cargando && _haySiguiente;
    }

    private sealed class FilaProducto : ContentView
    {
        private readonly Label _nombre = Ui.Etiqueta("", 15, negrita: true);
        private readonly Label _codigo = Ui.Etiqueta("", 12, color: Ui.TextoSuave);
        private readonly Label _precio = Ui.Etiqueta("", 16, negrita: true);
        private readonly Label _existencias = Ui.Etiqueta("", 12, negrita: true);
        private readonly Label _minimo = Ui.Etiqueta("", 12, color: Ui.TextoSuave);
        private readonly Border _stock;

        public FilaProducto(bool puedeEditar)
        {
            _stock = Ui.Tarjeta(_existencias, 0);
            _stock.Padding = new Thickness(7, 2);
            _stock.StrokeThickness = 0;
            _stock.VerticalOptions = LayoutOptions.Center;
            _minimo.VerticalOptions = LayoutOptions.Center;
            var precioStock = new FlexLayout { Wrap = FlexWrap.Wrap, AlignItems = FlexAlignItems.Center };
            _precio.Margin = new Thickness(0, 0, 7, 0);
            _minimo.Margin = new Thickness(7, 0, 0, 0);
            precioStock.Children.Add(_precio);
            precioStock.Children.Add(_stock);
            precioStock.Children.Add(_minimo);
            var datos = new VerticalStackLayout { Spacing = 2, Children = { _nombre, _codigo, precioStock } };
            var fila = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            };
            fila.Add(datos, 0);
            if (puedeEditar)
            {
                var editar = Ui.Etiqueta("Editar", 12, negrita: true, color: Color.FromArgb("#9A4628"));
                fila.Add(new VerticalStackLayout
                {
                    VerticalOptions = LayoutOptions.Center,
                    Children = { new Image { Source = "editar_producto.png", WidthRequest = 17, HeightRequest = 17 }, editar },
                }, 1);
            }
            Content = Ui.Tarjeta(fila, 11).Margen(0, 0, 0, 7);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (BindingContext is not ProductoDto producto)
                return;

            _nombre.Text = producto.Nombre;
            _codigo.Text = producto.CodigoBarras;
            _precio.Text = Ui.Precio(producto.PrecioVenta);
            _existencias.Text = $"Hay {producto.Stock:0.###}";
            var pocoStock = producto.StockBajo || producto.Stock <= 0;
            _existencias.TextColor = Color.FromArgb(pocoStock ? "#981F27" : "#17643E");
            _stock.BackgroundColor = Color.FromArgb(pocoStock ? "#FCE7E8" : "#E2F5E9");
            _minimo.Text = $"mín. {producto.StockMinimo:0.###}";
            _minimo.IsVisible = producto.StockMinimo > 0;
        }
    }
}
