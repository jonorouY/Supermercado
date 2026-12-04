using System.Net;
using Microsoft.Maui.Controls.Shapes;
using Supermercado.Contratos.Productos;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

internal sealed class PaginaEditarProducto : ContentPage
{
    private readonly Grid _pantalla = new();
    private readonly Entry _nombre = Ui.Campo("");
    private readonly Entry _codigo = Ui.Campo("");
    private readonly Entry _precio = Ui.CampoDecimal("");
    private readonly Entry _costo = Ui.CampoDecimal("");
    private readonly Entry _minimo = Ui.CampoDecimal("");
    private readonly Picker _categoria = new() { Title = "Sin categoría", BackgroundColor = Colors.Transparent };
    private readonly Button _escanear = Ui.BotonPrincipal("");
    private readonly Button _guardar = Ui.BotonPrincipal("Guardar cambios");
    private readonly Label _estado = Ui.Etiqueta("", 14, color: Ui.Rojo);
    private readonly BackButtonBehavior _volver = new();
    private readonly ProductoDto? _original;
    private readonly Action<ProductoDto> _alGuardar;
    private readonly View _grupoIva;
    private readonly decimal[] _tasas;
    private readonly List<Button> _botonesIva = [];
    private readonly Label _margen = Ui.Etiqueta("", 13, true);
    private readonly Label _existencias = Ui.Etiqueta("", 29, true);
    private readonly Label _nivel = Ui.Etiqueta("", 12, true);
    private readonly Border _nivelStock;
    private readonly ToolbarItem? _desactivar;
    private decimal _tasa;
    private decimal _stockActual;
    private bool _opcionesLeidas;
    private bool _cobraIva;
    private bool _guardando;

    public PaginaEditarProducto(ProductoDto? producto, Action<ProductoDto> alGuardar, string? codigoNuevo = null)
    {
        _original = producto;
        _stockActual = producto?.Stock ?? 0;
        _alGuardar = alGuardar;
        Title = producto is null ? "Nuevo producto" : "Editar producto";
        _guardar.Text = TextoGuardar;
        BackgroundColor = Ui.Fondo;
        Shell.SetBackButtonBehavior(this, _volver);
        Shell.SetTabBarIsVisible(this, false);

        _nombre.MaxLength = 200;
        _codigo.MaxLength = 50;
        _nombre.Text = producto?.Nombre;
        _codigo.Text = producto?.CodigoBarras ?? codigoNuevo;
        _precio.Text = producto?.PrecioVenta.ToString("0.##");
        _costo.Text = (producto?.Costo ?? 0).ToString("0.##");
        _minimo.Text = (producto?.StockMinimo ?? 0).ToString("0.###");
        _categoria.ItemsSource = producto?.Categoria is { } categoria ? new[] { "Sin categoría", categoria } : new[] { "Sin categoría" };
        _categoria.SelectedIndex = producto?.Categoria is null ? 0 : 1;
        _categoria.IsEnabled = false;
        _tasa = producto?.PorcentajeIva ?? 0m;
        _tasas = new[] { 0m, 5m, 19m, _tasa }.Distinct().Order().ToArray();
        _grupoIva = SelectorIva();
        _grupoIva.IsVisible = false;
        _escanear.HeightRequest = _escanear.WidthRequest = 44;
        _escanear.Padding = 0;
        _escanear.ImageSource = "escanear_codigo.png";
        _escanear.VerticalOptions = LayoutOptions.Center;
        SemanticProperties.SetDescription(_escanear, "Escanear código de barras");
        _escanear.Clicked += async (_, _) => await EscanearAsync();
        _guardar.Clicked += async (_, _) => await GuardarAsync();

        _nivelStock = Ui.Tarjeta(_nivel, 5);
        _nivelStock.StrokeThickness = 0;
        _nivelStock.VerticalOptions = LayoutOptions.Center;
        _minimo.TextChanged += (_, _) => MostrarStock();
        MostrarStock();
        if (producto is { Activo: true })
        {
            _desactivar = new ToolbarItem { Text = "Desactivar", Order = ToolbarItemOrder.Primary };
            _desactivar.Clicked += async (_, _) => await DesactivarAsync();
            ToolbarItems.Add(_desactivar);
        }

        var margen = Ui.Tarjeta(_margen, 10);
        margen.StrokeThickness = 0;
        void ActualizarMargen()
        {
            margen.IsVisible = Ui.LeerDecimal(_precio.Text, out var precio) && precio > 0 &&
                Ui.LeerDecimal(_costo.Text, out _);
            if (margen.IsVisible && Ui.LeerDecimal(_costo.Text, out var costo))
            {
                var diferencia = precio - costo;
                var negativo = diferencia < 0;
                margen.BackgroundColor = negativo ? EstiloReporte.RojoClaro : EstiloReporte.VerdeClaro;
                _margen.TextColor = negativo ? EstiloReporte.RojoTexto : EstiloReporte.VerdeTexto;
                _margen.Text = $"Margen bruto {Ui.Precio(diferencia)} · {diferencia / precio:P1}";
            }
        }
        _precio.TextChanged += (_, _) => ActualizarMargen();
        _costo.TextChanged += (_, _) => ActualizarMargen();
        ActualizarMargen();

        var inventario = new VerticalStackLayout { Spacing = 9 };
        var existencias = new VerticalStackLayout { Children =
            { Ui.Etiqueta(producto is null ? "Existencias iniciales" : "Existencias actuales", 13, color: Ui.TextoSuave), _existencias } };
        var stock = new Grid { ColumnSpacing = 5, ColumnDefinitions =
            { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        stock.Add(existencias, 0);
        stock.Add(_nivelStock, 1);
        inventario.Add(Recuadro(stock, 10));
        if (producto is { Activo: true })
            inventario.Add(AccionesInventario());
        inventario.Add(Campo("Mínimo de stock (avisar)", _minimo));

        var formulario = new VerticalStackLayout
        {
            Padding = new Thickness(15, 12, 15, 16),
            Spacing = 11,
            Children =
            {
                Seccion("Producto", "◇", Campo("Nombre", _nombre), Campo("Código de barras", _codigo, _escanear)),
                Seccion("Precio", "$", DosColumnas(Campo("Precio de venta", _precio), Campo("Costo", _costo)),
                    margen, _grupoIva),
                Seccion("Inventario", "▣", inventario),
                Seccion("Categoría", "▤", Recuadro(_categoria, 8)),
            },
        };
        var pie = new Border
        {
            BackgroundColor = Ui.Superficie,
            Stroke = Ui.Borde,
            Padding = new Thickness(15, 9),
            Content = new VerticalStackLayout { Spacing = 4, Children = { DisenoEntrada.Error(_estado), _guardar } },
        };
        var cuerpo = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
        };
        cuerpo.Add(new ScrollView { Content = formulario }, 0, 0);
        cuerpo.Add(pie, 0, 1);
        _pantalla.Add(cuerpo);
        Content = _pantalla;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_opcionesLeidas)
            return;
        _opcionesLeidas = true;

        var categorias = App.Api.CategoriasAsync();
        var cobraIva = App.Api.CobraIvaAsync();
        try
        {
            await Task.WhenAll(categorias, cobraIva);
        }
        catch (ErrorApiException ex)
        {
            if (await Ui.SesionVencidaAsync(this, ex))
                return;
            _estado.Text = "No se pudieron cargar todas las opciones. Los campos disponibles se pueden editar.";
        }

        if (categorias.IsCompletedSuccessfully)
        {
            var nombres = categorias.Result.Select(c => c.Nombre);
            if (_original?.Categoria is { } anterior)
                nombres = nombres.Append(anterior);
            var opciones = new[] { "Sin categoría" }.Concat(nombres.Distinct(StringComparer.OrdinalIgnoreCase).Order()).ToArray();
            _categoria.ItemsSource = opciones;
            _categoria.SelectedIndex = Array.IndexOf(opciones, _original?.Categoria ?? "Sin categoría");
            _categoria.IsEnabled = true;
        }
        _cobraIva = cobraIva.IsCompletedSuccessfully && cobraIva.Result;
        _grupoIva.IsVisible = _cobraIva;
    }

    protected override void OnDisappearing()
    {
        EscanerCodigos.CerrarEn(_pantalla);
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() =>
        EscanerCodigos.CerrarEn(_pantalla) || _guardando || base.OnBackButtonPressed();

    private View SelectorIva()
    {
        var fila = new Grid { ColumnSpacing = 4 };
        for (var i = 0; i < _tasas.Length; i++)
        {
            var tasa = _tasas[i];
            var boton = Ui.Pastilla($"{tasa:0.##} %");
            boton.Padding = 0;
            boton.MinimumHeightRequest = 44;
            boton.Clicked += (_, _) =>
            {
                _tasa = tasa;
                MarcarIva();
            };
            fila.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            fila.Add(boton, i);
            _botonesIva.Add(boton);
        }
        MarcarIva();
        return new VerticalStackLayout
        {
            Spacing = 4,
            Children = { Ui.Etiqueta("IVA", 13, true), Recuadro(fila, 4) },
        };
    }

    private void MarcarIva()
    {
        for (var i = 0; i < _botonesIva.Count; i++)
        {
            var elegido = _tasas[i] == _tasa;
            _botonesIva[i].BackgroundColor = elegido ? Colors.White : Colors.Transparent;
            _botonesIva[i].TextColor = elegido ? Ui.Texto : Ui.TextoSuave;
            _botonesIva[i].BorderWidth = elegido ? 1 : 0;
            SemanticProperties.SetDescription(_botonesIva[i], $"{_tasas[i]:0.##} por ciento{(elegido ? ", seleccionado" : "")}");
        }
    }

    private void MostrarStock()
    {
        var minimo = Ui.LeerDecimal(_minimo.Text, out var valor) ? valor : _original?.StockMinimo ?? 0;
        var bajo = _stockActual <= 0 || minimo > 0 && _stockActual <= minimo;
        _existencias.Text = $"{_stockActual:0.###}";
        _nivel.Text = _stockActual <= 0 ? "Sin stock" : bajo ? $"Bajo · mín. {minimo:0.###}"
            : minimo > 0 ? $"Bien · mín. {minimo:0.###}" : "En stock";
        _nivelStock.BackgroundColor = bajo ? EstiloReporte.RojoClaro : EstiloReporte.VerdeClaro;
        _nivel.TextColor = bajo ? EstiloReporte.RojoTexto : EstiloReporte.VerdeTexto;
    }

    private Grid AccionesInventario()
    {
        var fila = new Grid { ColumnSpacing = 4 };
        (string Texto, MovimientoFicha Modo)[] opciones =
            [("+ Llegó", MovimientoFicha.Llegada), ("= Conteo", MovimientoFicha.Conteo), ("− Daño", MovimientoFicha.Dano)];
        for (var i = 0; i < opciones.Length; i++)
        {
            var (texto, modo) = opciones[i];
            var boton = Ui.Pastilla(texto);
            boton.Padding = 0;
            boton.FontSize = 12;
            boton.MinimumHeightRequest = 44;
            Ui.Marcar(boton, false);
            boton.Clicked += async (_, _) => await MoverStockAsync(modo);
            fila.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            fila.Add(boton, i);
        }
        return fila;
    }

    private async Task MoverStockAsync(MovimientoFicha modo)
    {
        if (_guardando || _original is not { } producto)
            return;
        var (titulo, texto, nota) = modo switch
        {
            MovimientoFicha.Llegada => ("Llegó mercancía", "¿Cuánto inventario llegó?", "Recepción desde la ficha móvil"),
            MovimientoFicha.Conteo => ("Conteo físico", $"Existencias mostradas: {_stockActual:0.###}. Escribe el total contado.", "Conteo físico desde la ficha móvil"),
            _ => ("Descontar por daño", "¿Cuánto inventario se dañó?", "Daño registrado desde la ficha móvil"),
        };
        CambiarGuardando(true);
        _estado.Text = "";
        try
        {
            var entrada = await DisplayPromptAsync(titulo, texto, "Registrar", "Cancelar", keyboard: Keyboard.Numeric);
            if (entrada is null)
                return;
            if (!Ui.LeerDecimal(entrada, out var cantidad) || cantidad > GuardarProductoDto.MaximoStock ||
                cantidad != decimal.Round(cantidad, 3) || modo != MovimientoFicha.Conteo && cantidad == 0)
            {
                _estado.Text = "Escribe una cantidad válida con hasta tres decimales.";
                return;
            }
            if (modo == MovimientoFicha.Conteo)
            {
                var actual = await App.Api.ProductoAsync(producto.Id);
                if (actual.Stock != _stockActual)
                {
                    _stockActual = actual.Stock;
                    MostrarStock();
                    _estado.Text = "Las existencias cambiaron. Revisa el conteo e inténtalo otra vez.";
                    return;
                }
            }
            var cambio = modo switch
            {
                MovimientoFicha.Conteo => cantidad - _stockActual,
                MovimientoFicha.Dano => -cantidad,
                _ => cantidad,
            };
            if (cambio == 0)
                return;
            var actualizado = modo == MovimientoFicha.Llegada
                ? await App.Api.RecibirMercanciaAsync(producto.Id, cambio, nota)
                : await App.Api.AjustarStockAsync(producto.Id, new AjusteStockDto(cambio, TipoMovimiento.Ajuste, nota));
            _stockActual = actualizado.Stock;
            MostrarStock();
        }
        catch (ErrorApiException ex)
        {
            if (!await Ui.SesionVencidaAsync(this, ex))
            {
                _estado.Text = ex.Estado is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway
                    ? $"{ex.Message}\nVuelve a abrir la ficha para verificar las existencias antes de repetir."
                    : ex.Message;
            }
        }
        finally { CambiarGuardando(false); }
    }

    private async Task DesactivarAsync()
    {
        if (_guardando || _original is not { } producto)
            return;
        CambiarGuardando(true);
        _estado.Text = "";
        try
        {
            if (!await DisplayAlertAsync("¿Desactivar producto?", $"{producto.Nombre} dejará de aparecer en el catálogo activo.",
                "Desactivar", "Cancelar"))
                return;
            await App.Api.DesactivarProductoAsync(producto.Id);
            _alGuardar(producto with { Activo = false });
            await Navigation.PopAsync();
        }
        catch (ErrorApiException ex)
        {
            if (!await Ui.SesionVencidaAsync(this, ex))
                _estado.Text = ex.Message;
        }
        finally { CambiarGuardando(false); }
    }

    private async Task EscanearAsync()
    {
        _escanear.IsEnabled = false;
        try
        {
            var codigo = await EscanerCodigos.LeerAsync(this, _pantalla, _codigo);
            if (codigo is not null)
                _codigo.Text = codigo;
        }
        finally
        {
            _escanear.IsEnabled = !_guardando;
        }
    }

    private async Task GuardarAsync()
    {
        if (_guardando)
            return;
        if (!Ui.LeerDecimal(_precio.Text, out var precio) || !Ui.LeerDecimal(_costo.Text, out var costo)
            || !Ui.LeerDecimal(_minimo.Text, out var minimo))
        {
            _estado.Text = "Revise el precio, el costo y el mínimo de stock.";
            return;
        }

        var tasa = _cobraIva ? _tasa : _original?.PorcentajeIva ?? 0m;
        var categoria = _categoria.SelectedIndex == 0 ? "" : _categoria.SelectedItem as string;
        var datos = new GuardarProductoDto(_codigo.Text?.Trim() ?? "", _nombre.Text?.Trim() ?? "", precio, costo,
            tasa, Stock: 0m, StockMinimo: minimo, Categoria: (categoria ?? "") == (_original?.Categoria ?? "") ? null : categoria);
        CambiarGuardando(true);
        _estado.Text = "";
        try
        {
            var actualizado = _original is null ? await App.Api.CrearProductoAsync(datos)
                : await App.Api.ActualizarProductoAsync(_original, datos);
            _alGuardar(actualizado);
            await Navigation.PopAsync();
        }
        catch (ErrorApiException ex)
        {
            if (await Ui.SesionVencidaAsync(this, ex))
                return;
            _estado.Text = _original is not null && ex.Estado == HttpStatusCode.Conflict
                ? "El producto cambió en otra caja. Vuelve al catálogo y abre la ficha otra vez."
                : ex.Message;
        }
        finally
        {
            CambiarGuardando(false);
        }
    }

    private void CambiarGuardando(bool guardando)
    {
        _guardando = guardando;
        _guardar.IsEnabled = _escanear.IsEnabled = _volver.IsEnabled = !guardando;
        if (_desactivar is not null)
            _desactivar.IsEnabled = !guardando;
        _guardar.Text = guardando ? "Guardando…" : TextoGuardar;
    }

    private string TextoGuardar => _original is null ? "Crear producto" : "Guardar cambios";

    private static View Campo(string etiqueta, Entry entrada, View? accion = null) =>
        DisenoEntrada.Campo(etiqueta, entrada, accion, Color.FromArgb("#F8F5F0"));

    private static Border Recuadro(View vista, int relleno)
    {
        var borde = Ui.Tarjeta(vista, relleno);
        borde.BackgroundColor = Color.FromArgb("#F8F5F0");
        return borde;
    }

    private static Border Seccion(string titulo, string simbolo, params View[] vistas)
    {
        var icono = Ui.Tarjeta(Ui.Etiqueta(simbolo, 15, true, Color.FromArgb("#9A4628")), 5);
        icono.BackgroundColor = Ui.AcentoSuave;
        icono.StrokeThickness = 0;
        icono.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        var texto = Ui.Etiqueta(titulo.ToUpperInvariant(), 13, true, Color.FromArgb("#9A4628"));
        texto.CharacterSpacing = 1.4;
        texto.VerticalOptions = LayoutOptions.Center;
        var seccion = new VerticalStackLayout { Spacing = 9 };
        seccion.Add(new HorizontalStackLayout { Spacing = 7, Children = { icono, texto } });
        foreach (var vista in vistas)
            seccion.Add(vista);
        var tarjeta = Ui.Tarjeta(seccion, 13);
        tarjeta.StrokeShape = new RoundRectangle { CornerRadius = 18 };
        return tarjeta;
    }

    private static Grid DosColumnas(View primero, View segundo)
    {
        var fila = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
        };
        fila.Add(primero, 0);
        fila.Add(segundo, 1);
        return fila;
    }

    private enum MovimientoFicha { Llegada, Conteo, Dano }
}
