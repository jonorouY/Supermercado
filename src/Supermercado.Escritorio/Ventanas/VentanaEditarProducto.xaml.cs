using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Formulario para crear un producto nuevo o modificar uno que ya existe.
/// Revisa los datos antes de enviarlos y muestra cada error junto al campo que hay que corregir.
/// Al guardar bien, se cierra y deja el producto guardado en <see cref="Guardado"/>.
/// </summary>
public partial class VentanaEditarProducto : Window
{
    /// <summary>Tarifas de IVA de Colombia que se ofrecen en la lista.</summary>
    private static readonly decimal[] TarifasIva = [19m, 5m, 0m];

    private readonly ClienteApi _api;
    private readonly ProductoDto? _existente;
    private readonly decimal? _stockMostrado;
    private bool _guardando;

    /// <param name="existente">Producto a modificar, o null para crear uno nuevo.</param>
    /// <param name="codigoInicial">Para un producto nuevo: código ya escrito (por ejemplo, uno que no se encontró en la caja).</param>
    public VentanaEditarProducto(ClienteApi api, ProductoDto? existente, string? codigoInicial = null)
    {
        InitializeComponent();
        _api = api;
        _existente = existente;

        var tarifas = TarifasIva.ToList();
        if (existente is not null && !tarifas.Contains(existente.PorcentajeIva))
            tarifas.Add(existente.PorcentajeIva); // por si se guardó una tarifa distinta antes
        ListaIva.ItemsSource = tarifas.Select(t => new OpcionIva(t)).ToList();

        if (existente is null)
        {
            Title = "Nuevo producto";
            TextoTitulo.Text = "Nuevo producto";
            CajaCodigo.Text = codigoInicial?.Trim() ?? "";
            CajaStock.Text = "0";
            CajaStockMinimo.Text = "0";
            ListaIva.SelectedIndex = 0; // 19 %
            CasillaActivo.IsChecked = true;
            CasillaActivo.Visibility = Visibility.Collapsed; // un producto nuevo siempre empieza activo
        }
        else
        {
            Title = "Modificar producto";
            TextoTitulo.Text = "Modificar producto";
            CajaCodigo.Text = existente.CodigoBarras;
            CajaNombre.Text = existente.Nombre;
            CajaPrecio.Text = Numeros.MostrarPrecio(existente.PrecioVenta);
            CajaCosto.Text = Numeros.MostrarPrecio(existente.Costo);
            CajaStock.Text = Numeros.MostrarCantidad(existente.Stock);
            CajaStockMinimo.Text = Numeros.MostrarCantidad(existente.StockMinimo);
            CajaCodigoBalanza.Text = existente.CodigoBalanza ?? "";
            ListaCategorias.Text = existente.Categoria ?? "";
            // Se guarda tal como se mostró (por si el formato redondea), para que la diferencia sea exacta.
            _stockMostrado = Numeros.IntentarLeerStock(CajaStock.Text, out var mostrado) ? mostrado : existente.Stock;
            ListaIva.SelectedIndex = tarifas.IndexOf(existente.PorcentajeIva);
            CasillaActivo.IsChecked = existente.Activo;
        }
    }

    /// <summary>El producto tal como quedó guardado en el servidor.</summary>
    public ProductoDto? Guardado { get; private set; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // Las categorías que ya existen, para escoger (sin borrar lo que ya está escrito).
        try
        {
            var escrito = ListaCategorias.Text;
            ListaCategorias.ItemsSource = (await _api.ListarCategoriasAsync()).Select(c => c.Nombre).ToList();
            ListaCategorias.Text = escrito;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            // Se puede escribir la categoría a mano.
        }

        // Si ya viene el código (producto nuevo desde la caja), se empieza por el nombre.
        var primero = _existente is null && CajaCodigo.Text.Length > 0 ? CajaNombre : CajaCodigo;
        primero.Focus();
        primero.SelectAll();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // El lector de código de barras presiona Enter al final: en el campo del código, Enter pasa
        // al siguiente campo en vez de guardar.
        if (e.Key == Key.Enter && CajaCodigo.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            CajaNombre.Focus();
            CajaNombre.SelectAll();
        }
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_guardando)
            return;

        LimpiarErrores();
        if (!LeerFormulario(out var datos))
            return;

        if (!ConfirmarAdvertencias(datos))
            return;

        _guardando = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            Guardado = _existente is null
                ? await _api.CrearProductoAsync(datos)
                : await _api.ActualizarProductoAsync(_existente.Id, datos);
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            MostrarErroresServidor(ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorGeneral.Text = "No se pudo conectar con el servidor. Revise la red e intente de nuevo.\n" +
                                "(Si sale que el código ya existe, es porque alcanzó a guardarse: cierre y búsquelo).";
        }
        finally
        {
            _guardando = false;
            BotonGuardar.IsEnabled = true;
        }
    }

    /// <summary>Lee y revisa lo que se escribió. Si algo está mal, lo marca y devuelve false.</summary>
    private bool LeerFormulario(out GuardarProductoDto datos)
    {
        var errores = new Dictionary<string, string[]>();

        if (!Numeros.IntentarLeerPrecio(CajaPrecio.Text, out var precio))
            errores[nameof(GuardarProductoDto.PrecioVenta)] = [string.IsNullOrWhiteSpace(CajaPrecio.Text)
                ? "Escriba el precio de venta."
                : "Precio no válido. Escríbalo sin letras, por ejemplo 2800 o 2.800 (use coma para centavos)."];

        var costo = 0m;
        if (!string.IsNullOrWhiteSpace(CajaCosto.Text) && !Numeros.IntentarLeerPrecio(CajaCosto.Text, out costo))
            errores[nameof(GuardarProductoDto.Costo)] = ["Costo no válido. Escríbalo sin letras, por ejemplo 2100 o 2.100."];

        var stock = 0m;
        if (!string.IsNullOrWhiteSpace(CajaStock.Text) && !Numeros.IntentarLeerStock(CajaStock.Text, out stock))
            errores[nameof(GuardarProductoDto.Stock)] = ["Inventario no válido. Ejemplo: 24, o 12,5 para productos por peso (máximo 3 decimales)."];

        var minimo = 0m;
        if (!string.IsNullOrWhiteSpace(CajaStockMinimo.Text)
            && (!Numeros.IntentarLeerStock(CajaStockMinimo.Text, out minimo) || minimo < 0))
            errores[nameof(GuardarProductoDto.StockMinimo)] = ["Mínimo no válido. Ejemplo: 5, o 2,5 para productos por peso (0 = no avisar)."];

        var iva = (ListaIva.SelectedItem as OpcionIva)?.Porcentaje ?? 19m;

        // Al modificar se envía también lo que el formulario mostraba al abrirse: el servidor aplica solo
        // la diferencia, así no se pierden las ventas que las cajas hicieron mientras tanto. Y la versión,
        // para avisar si otra persona guardó cambios en este producto al mismo tiempo.
        datos = new GuardarProductoDto(
            CajaCodigo.Text.Trim(),
            CajaNombre.Text.Trim(),
            precio,
            costo,
            iva,
            stock,
            CasillaActivo.IsChecked == true,
            StockAnterior: _stockMostrado,
            Version: _existente?.Version,
            StockMinimo: minimo,
            CodigoBalanza: CajaCodigoBalanza.Text.Trim(), // vacío = el producto no se pesa
            Categoria: ListaCategorias.Text.Trim());      // vacío = sin categoría; si es nueva, se crea

        // Las mismas reglas que revisa el servidor (para no esperar la respuesta de la red).
        foreach (var (campo, mensajes) in datos.Validar())
            errores.TryAdd(campo, mensajes);

        if (errores.Count == 0)
            return true;

        MostrarErrores(errores);
        return false;
    }

    /// <summary>Datos que se pueden guardar pero que suelen ser un error de digitación.</summary>
    private bool ConfirmarAdvertencias(GuardarProductoDto datos)
    {
        var avisos = new List<string>();
        if (datos.PrecioVenta == 0)
            avisos.Add("El precio de venta es $ 0: el producto saldría gratis.");
        else if (datos.Costo > datos.PrecioVenta)
            avisos.Add($"El costo ({datos.Costo:C0}) es mayor que el precio de venta ({datos.PrecioVenta:C0}): se vendería con pérdida.");

        if (avisos.Count == 0)
            return true;

        return MessageBox.Show(this, string.Join("\n", avisos) + "\n\n¿Guardar de todas formas?", "Revisar precio",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void MostrarErroresServidor(ErrorApiException ex)
    {
        if (ex.Errores.Count > 0)
            MostrarErrores(ex.Errores);
        else
            ErrorGeneral.Text = ex.Message;
    }

    /// <summary>Pone cada mensaje debajo de su campo y lleva el cursor al primer campo con error.</summary>
    private void MostrarErrores(IReadOnlyDictionary<string, string[]> errores)
    {
        var otros = new List<string>();
        foreach (var (campo, mensajes) in errores)
        {
            var etiqueta = EtiquetaDeError(campo);
            if (etiqueta is null)
                otros.Add(string.Join(" ", mensajes));
            else
                etiqueta.Text = string.Join(" ", mensajes);
        }

        if (otros.Count > 0)
            ErrorGeneral.Text = string.Join("\n", otros);

        // Lleva el cursor al primer campo con error, en el orden del formulario.
        var campos = new (TextBox Caja, TextBlock Error)[]
        {
            (CajaCodigo, ErrorCodigo), (CajaNombre, ErrorNombre), (CajaPrecio, ErrorPrecio),
            (CajaCosto, ErrorCosto), (CajaStock, ErrorStock),
        };
        var primero = campos.FirstOrDefault(c => c.Error.Text.Length > 0).Caja;
        if (primero is not null)
        {
            primero.Focus();
            primero.SelectAll();
        }
        System.Media.SystemSounds.Beep.Play();
    }

    private TextBlock? EtiquetaDeError(string campo) => campo.ToLowerInvariant() switch
    {
        "codigobarras" => ErrorCodigo,
        "nombre" => ErrorNombre,
        "precioventa" => ErrorPrecio,
        "costo" => ErrorCosto,
        "stock" or "stockminimo" => ErrorStock,
        _ => null,
    };

    private void LimpiarErrores()
    {
        foreach (var etiqueta in new[] { ErrorCodigo, ErrorNombre, ErrorPrecio, ErrorCosto, ErrorStock, ErrorGeneral })
            etiqueta.Text = "";
    }

    private sealed record OpcionIva(decimal Porcentaje)
    {
        public override string ToString() => Porcentaje == 0 ? "0 % (exento / excluido)" : $"{Porcentaje:0.##} %";
    }
}
