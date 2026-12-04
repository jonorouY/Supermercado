using System.Net;
using Supermercado.Contratos.Productos;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil.Paginas;

public sealed class PaginaRecepcion : ContentPage
{
    private readonly Entry _codigo = Ui.Campo("Código de barras");
    private readonly Button _buscar = Ui.BotonTexto("Buscar por código");
    private readonly Button _escanear = Ui.BotonPrincipal("Escanear con cámara");
    private readonly Entry _cantidad = Ui.CampoDecimal("Cantidad recibida");
    private readonly Entry _nota = Ui.Campo("Nota (opcional)");
    private readonly Button _guardar = Ui.BotonPrincipal("Registrar entrada");
    private readonly Label _productoNombre = Ui.Etiqueta("", 18, negrita: true);
    private readonly Label _existencias = Ui.Etiqueta("", color: Ui.TextoSuave);
    private readonly Label _estado = Ui.Etiqueta("");
    private readonly BackButtonBehavior _volver = new();
    private readonly Grid _pantalla = new();
    private readonly Border _ficha;
    private ProductoDto? _producto;
    private bool _ocupada;
    private bool _bloqueada;

    public PaginaRecepcion()
    {
        Title = "Recibir mercancía";
        BackgroundColor = Ui.Fondo;
        Shell.SetBackButtonBehavior(this, _volver);

        _codigo.ReturnType = ReturnType.Search;
        _nota.MaxLength = AjusteStockDto.MaximoNota;
        SemanticProperties.SetDescription(_codigo, "Código de barras del producto recibido");
        SemanticProperties.SetDescription(_cantidad, "Cantidad recibida");
        SemanticProperties.SetDescription(_nota, "Nota opcional de la recepción");
        _codigo.Completed += async (_, _) => await BuscarAsync();
        _buscar.Clicked += async (_, _) => await BuscarAsync();
        _escanear.Clicked += async (_, _) => await AbrirEscanerAsync();
        _guardar.Clicked += async (_, _) => await GuardarAsync();

        var datos = new VerticalStackLayout
        {
            Spacing = 8,
            Children = { _productoNombre, _existencias, _cantidad, _nota, _guardar },
        };
        _ficha = Ui.Tarjeta(datos);
        _ficha.IsVisible = false;
        _codigo.TextChanged += (_, _) => LimpiarProducto();

        _pantalla.Add(new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(16, 12),
                Spacing = 10,
                Children = { _escanear, _codigo, _buscar, _ficha, _estado },
            },
        });
        Content = _pantalla;
        ActualizarControles();
    }

    protected override bool OnBackButtonPressed() =>
        EscanerCodigos.CerrarEn(_pantalla) || _ocupada || base.OnBackButtonPressed();

    protected override void OnDisappearing()
    {
        EscanerCodigos.CerrarEn(_pantalla);
        base.OnDisappearing();
    }

    private async Task AbrirEscanerAsync()
    {
        if (_ocupada || _bloqueada)
            return;

        MostrarEstado("");
        _escanear.IsEnabled = false;
        string? codigo;
        try
        {
            codigo = await EscanerCodigos.LeerAsync(this, _pantalla, _codigo);
        }
        finally
        {
            ActualizarControles();
        }
        if (codigo is not null)
        {
            _codigo.Text = codigo;
            await BuscarAsync();
        }
    }

    private async Task BuscarAsync()
    {
        if (_ocupada || _bloqueada)
            return;

        _codigo.Unfocus();
        LimpiarProducto();
        var codigo = _codigo.Text?.Trim();
        if (string.IsNullOrEmpty(codigo))
        {
            MostrarEstado("Escanee o escriba el código de barras.", error: true);
            return;
        }

        MostrarOcupada(true);
        MostrarEstado("Buscando producto…");
        try
        {
            var producto = await App.Api.ProductoPorCodigoAsync(codigo);
            if (producto is null)
                MostrarEstado($"No se encontró un producto con el código {codigo}.", error: true);
            else if (!producto.Activo)
                MostrarEstado($"«{producto.Nombre}» está inactivo.", error: true);
            else
            {
                MostrarProducto(producto);
                MostrarEstado("");
            }
        }
        catch (ErrorApiException ex)
        {
            if (!await Ui.SesionVencidaAsync(this, ex))
                MostrarEstado(ex.Message, error: true);
        }
        finally
        {
            MostrarOcupada(false);
        }
    }

    private async Task GuardarAsync()
    {
        if (_ocupada || _bloqueada || _producto is not { } producto)
            return;

        if (!Ui.LeerDecimal(_cantidad.Text, out var cantidad) || cantidad <= 0)
        {
            MostrarEstado("Escriba una cantidad mayor que cero.", error: true);
            return;
        }

        _cantidad.Unfocus();
        _nota.Unfocus();
        MostrarOcupada(true);
        try
        {
            if (!await DisplayAlertAsync("Registrar entrada", $"¿Sumar {cantidad:0.###} a «{producto.Nombre}»?",
                "Registrar", "Cancelar"))
                return;

            MostrarEstado("Registrando entrada…");
            var actualizado = await App.Api.RecibirMercanciaAsync(producto.Id, cantidad, _nota.Text);
            MostrarProducto(actualizado);
            _cantidad.Text = "";
            _nota.Text = "";
            MostrarEstado($"Entrada registrada. Existencias actuales: {actualizado.Stock:0.###}.");
        }
        catch (ErrorApiException ex) when ((int)ex.Estado >= 500)
        {
            _bloqueada = true;
            MostrarEstado("No se pudo confirmar la entrada. Revise los movimientos del producto en la caja " +
                "antes de registrarla otra vez.", error: true);
        }
        catch (ErrorApiException ex)
        {
            if (await Ui.SesionVencidaAsync(this, ex))
                return;

            _bloqueada = ex.Estado == HttpStatusCode.Forbidden;
            MostrarEstado(ex.Message, error: true);
        }
        finally
        {
            MostrarOcupada(false);
        }
    }

    private void MostrarProducto(ProductoDto producto)
    {
        _producto = producto;
        _productoNombre.Text = producto.Nombre;
        _existencias.Text = $"Existencias {producto.Stock:0.###}";
        _ficha.IsVisible = true;
    }

    private void LimpiarProducto()
    {
        _producto = null;
        _ficha.IsVisible = false;
        _cantidad.Text = "";
        _nota.Text = "";
        MostrarEstado("");
        ActualizarControles();
    }

    private void MostrarEstado(string texto, bool error = false)
    {
        _estado.Text = texto;
        _estado.TextColor = error ? Ui.Rojo : Ui.TextoSuave;
        _estado.IsVisible = texto.Length > 0;
    }

    private void MostrarOcupada(bool ocupada)
    {
        _ocupada = ocupada;
        ActualizarControles();
    }

    private void ActualizarControles()
    {
        var disponible = !_ocupada && !_bloqueada;
        _codigo.IsEnabled = _buscar.IsEnabled = _escanear.IsEnabled = disponible;
        _cantidad.IsEnabled = _nota.IsEnabled = _guardar.IsEnabled = disponible && _producto is not null;
        _volver.IsEnabled = !_ocupada;
    }
}
