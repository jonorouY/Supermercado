using System.Globalization;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Inventario de un producto (tecla F3 en Administrar productos): registrar mercancía que llegó (con su
/// proveedor y el costo nuevo), corregir con un conteo físico o descontar daños y pérdidas, y ver el historial
/// con quién lo hizo y en cuánto quedó. Los cambios se envían como cantidades relativas, así no se pisan las
/// ventas de las otras cajas.
/// </summary>
public partial class VentanaInventario : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");
    private const string PrefijoConteo = "Conteo físico";
    private const string PrefijoPerdida = "Daño o pérdida";

    private readonly ClienteApi _api;
    private ProductoDto _producto;
    private List<FilaMovimiento> _filas = [];
    private bool _ocupado;

    public VentanaInventario(ClienteApi api, ProductoDto producto)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaCosto);
        _api = api;
        _producto = producto;
        MostrarProducto();
        CajaCosto.Text = Numeros.MostrarPrecio(producto.Costo);
    }

    /// <summary>True si se registró algún movimiento (la lista de productos se actualiza).</summary>
    public bool HuboCambios { get; private set; }

    private enum Modo { Compra, Conteo, Perdida }

    private Modo ModoActual =>
        OpcionConteo.IsChecked == true ? Modo.Conteo
        : OpcionPerdida.IsChecked == true ? Modo.Perdida
        : Modo.Compra;

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ActualizarEtiquetas();
        CajaCantidad.Focus();
        await Task.WhenAll(CargarAsync(), CargarProveedoresAsync());
    }

    // ───────────────────────────── Teclado ─────────────────────────────

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                return;
            case Key.F2:
                e.Handled = true;
                OpcionCompra.IsChecked = true;
                break;
            case Key.F3:
                e.Handled = true;
                OpcionConteo.IsChecked = true;
                break;
            case Key.F4:
                e.Handled = true;
                OpcionPerdida.IsChecked = true;
                break;
            case Key.Enter when !ListaProveedores.IsDropDownOpen:
                e.Handled = true;
                await GuardarAsync();
                return;
            default:
                return;
        }

        CajaCantidad.Focus();
        CajaCantidad.SelectAll();
    }

    private void Opcion_Checked(object sender, RoutedEventArgs e) => ActualizarEtiquetas();

    private void CajaCantidad_TextChanged(object sender, TextChangedEventArgs e) => ActualizarVistaPrevia();

    private void CajaCosto_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TextoAvisoCosto is null)
            return;
        var cambia = LeerCostoNuevo() is not null;
        TextoAvisoCosto.Text = cambia ? "actualiza el costo" : "costo actual";
        TextoAvisoCosto.Foreground = Recurso(cambia ? "AcentoTexto" : "TextoSuave");
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

    private void Volver_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            Close();
    }

    private void Filtro_Checked(object sender, RoutedEventArgs e) => MostrarFiltrados();

    // ───────────────────────────── Acciones ─────────────────────────────

    /// <summary>Trae del servidor el stock actual y el historial.</summary>
    private async Task CargarAsync()
    {
        try
        {
            var actual = await _api.ObtenerProductoAsync(_producto.Id);
            if (actual is not null)
                _producto = actual;
            MostrarProducto();

            var movimientos = await _api.MovimientosAsync(_producto.Id);
            _filas = ArmarFilas(movimientos, _producto.Stock);
            MostrarFiltrados();
            MostrarResumen(movimientos);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar el inventario: " + ex.Message);
        }
    }

    /// <summary>Los proveedores para escoger de quién llegó la mercancía. Si el usuario no los puede ver, se oculta.</summary>
    private async Task CargarProveedoresAsync()
    {
        try
        {
            var proveedores = await _api.ListarProveedoresAsync();
            ListaProveedores.ItemsSource = new[] { new OpcionProveedor(0, "Sin proveedor") }
                .Concat(proveedores.Select(p => new OpcionProveedor(p.Id, p.Nombre))).ToList();
            ListaProveedores.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            PanelProveedor.Visibility = Visibility.Collapsed;
        }
    }

    private async Task GuardarAsync()
    {
        var modo = ModoActual;
        decimal escrito;
        var valido = modo == Modo.Conteo
            ? Numeros.IntentarLeerStock(CajaCantidad.Text, out escrito) && escrito >= 0
            : Numeros.IntentarLeerCantidad(CajaCantidad.Text, out escrito);
        if (!valido)
        {
            MostrarError(modo == Modo.Conteo
                ? "Escriba cuántas unidades contó (cero o más, máximo 3 decimales)."
                : "Escriba una cantidad mayor que cero (máximo 3 decimales).");
            CajaCantidad.Focus();
            CajaCantidad.SelectAll();
            return;
        }

        decimal? costoNuevo = null;
        if (modo == Modo.Compra && CajaCosto.Text.Trim().Length > 0)
        {
            if (!Numeros.IntentarLeerDinero(CajaCosto.Text, out var costo) || costo <= 0)
            {
                MostrarError("Escriba el costo por unidad en pesos (por ejemplo 1.900), o déjelo como estaba.");
                CajaCosto.Focus();
                CajaCosto.SelectAll();
                return;
            }
            if (costo != _producto.Costo)
                costoNuevo = costo;
        }

        _ocupado = true;
        try
        {
            decimal cambio;
            if (modo == Modo.Conteo)
            {
                // Se lee el stock justo antes de guardar, por si otra caja vendió mientras se contaba.
                _producto = await _api.ObtenerProductoAsync(_producto.Id) ?? _producto;
                MostrarProducto();
                cambio = escrito - _producto.Stock;
                if (cambio == 0)
                {
                    MostrarInfo("El inventario ya está en " + Numeros.MostrarCantidad(escrito) + ". No hubo que corregir nada.");
                    LimpiarFormulario();
                    return;
                }
            }
            else
            {
                cambio = modo == Modo.Compra ? escrito : -escrito;
            }

            var proveedor = modo == Modo.Compra && ListaProveedores.SelectedItem is OpcionProveedor { Id: > 0 } p ? p.Nombre : null;
            var datos = new AjusteStockDto(cambio, modo == Modo.Compra ? TipoMovimiento.Compra : TipoMovimiento.Ajuste,
                ArmarNota(modo, proveedor, CajaNota.Text), costoNuevo);
            _producto = await _api.AjustarStockAsync(_producto.Id, datos);
            HuboCambios = true;

            MostrarProducto();
            LimpiarFormulario();
            await CargarAsync();
            MostrarInfo($"Listo: {FormatoCambio(cambio)}. Inventario actual: {Numeros.MostrarCantidad(_producto.Stock)}." +
                        (costoNuevo is { } c ? $" Costo nuevo: {Pesos(c)}." : ""));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo guardar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
            CajaCantidad.Focus();
        }
    }

    /// <summary>La nota que queda en el historial. Conteo y pérdida llevan su motivo adelante; la compra, el proveedor.</summary>
    private static string? ArmarNota(Modo modo, string? proveedor, string? texto)
    {
        var nota = (texto ?? "").Trim();
        var prefijo = modo switch
        {
            Modo.Conteo => PrefijoConteo,
            Modo.Perdida => PrefijoPerdida,
            _ => proveedor,
        };

        var completa = prefijo is null ? nota
            : nota.Length == 0 ? prefijo
            : modo == Modo.Compra ? $"{prefijo} · {nota}"
            : $"{prefijo}: {nota}";

        if (completa.Length == 0)
            return null;
        return completa.Length <= AjusteStockDto.MaximoNota ? completa : completa[..AjusteStockDto.MaximoNota];
    }

    /// <summary>El costo escrito si es válido y distinto del actual; null si no cambia.</summary>
    private decimal? LeerCostoNuevo() =>
        Numeros.IntentarLeerDinero(CajaCosto.Text, out var costo) && costo > 0 && costo != _producto.Costo ? costo : null;

    // ───────────────────────────── Pantalla ─────────────────────────────

    private void MostrarProducto()
    {
        TextoProducto.Text = _producto.Nombre;
        TextoDatosProducto.Text = $"Código {_producto.CodigoBarras} · Precio {Pesos(_producto.PrecioVenta)}";
        TextoStock.Text = Numeros.MostrarCantidad(_producto.Stock);
        TextoStock.Foreground = Recurso(_producto.Stock < 0 ? "Rojo" : "Acento");

        PastillaMinimo.Visibility = _producto.StockMinimo > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoMinimo.Text = "Mínimo " + Numeros.MostrarCantidad(_producto.StockMinimo);
        TextoMinimoEstado.Text = _producto.StockBajo ? "bajo" : "bien";
        TextoMinimoEstado.Foreground = new SolidColorBrush(_producto.StockBajo ? Color.FromRgb(0xFF, 0x8A, 0x7A) : Color.FromRgb(0x5F, 0xD3, 0x8D));
        ActualizarVistaPrevia();
    }

    private void ActualizarEtiquetas()
    {
        if (EtiquetaCantidad is null || PanelCompra is null)
            return; // todavía se está construyendo la ventana

        EtiquetaCantidad.Text = ModoActual switch
        {
            Modo.Conteo => "Cuántas hay (contadas)",
            Modo.Perdida => "Cantidad dañada o perdida",
            _ => "Cantidad que llegó",
        };
        PanelCompra.Visibility = ModoActual == Modo.Compra ? Visibility.Visible : Visibility.Collapsed;
        ActualizarVistaPrevia();
    }

    /// <summary>Muestra "12 → 36" mientras se escribe: verde si sube, rojo si baja.</summary>
    private void ActualizarVistaPrevia()
    {
        if (TextoQuedara is null || CajaCantidad is null)
            return;

        var modo = ModoActual;
        var valido = modo == Modo.Conteo
            ? Numeros.IntentarLeerStock(CajaCantidad.Text, out var escrito) && escrito >= 0
            : Numeros.IntentarLeerCantidad(CajaCantidad.Text, out escrito);
        var cambio = !valido ? 0 : modo switch
        {
            Modo.Conteo => escrito - _producto.Stock,
            Modo.Perdida => -escrito,
            _ => escrito,
        };
        var quedara = _producto.Stock + cambio;
        TextoQuedara.Text = valido
            ? $"{Numeros.MostrarCantidad(_producto.Stock)} → {Numeros.MostrarCantidad(quedara)}"
            : Numeros.MostrarCantidad(_producto.Stock);

        var (fondo, color) = !valido || cambio == 0 ? ("Chip", "TextoSuave") : cambio > 0 ? ("ExitoSuave", "Exito") : ("RojoSuave", "Rojo");
        BordeQuedara.Background = Recurso(fondo);
        TextoQuedara.Foreground = TextoQuedaraTitulo.Foreground = Recurso(color);
        TextoQuedaraTitulo.Text = valido && cambio == 0 && modo == Modo.Conteo ? "COINCIDE, NO CAMBIA" : "QUEDARÁ EN";
    }

    private void LimpiarFormulario()
    {
        CajaCantidad.Clear();
        CajaNota.Clear();
        CajaCosto.Text = Numeros.MostrarPrecio(_producto.Costo);
        ActualizarVistaPrevia();
    }

    private void MostrarFiltrados()
    {
        if (TablaMovimientos is null)
            return;
        var filtradas = _filas.Where(f =>
            FiltroEntradas.IsChecked == true ? f.Clase == ClaseMovimiento.Entrada
            : FiltroSalidas.IsChecked == true ? f.Clase == ClaseMovimiento.Salida
            : FiltroConteos.IsChecked == true ? f.Clase == ClaseMovimiento.Conteo
            : true).ToList();
        TablaMovimientos.ItemsSource = filtradas;
        TextoSinMovimientos.Visibility = filtradas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Entradas y salidas de los últimos 7 días, y para cuántos días alcanza al ritmo de venta.</summary>
    private void MostrarResumen(IReadOnlyList<MovimientoInventarioDto> movimientos)
    {
        var desde = DateTimeOffset.Now.AddDays(-7);
        var semana = movimientos.Where(m => m.FechaHora >= desde && !EsConteo(m)).ToList();
        var entradas = semana.Where(m => m.Cantidad > 0).Sum(m => m.Cantidad);
        var salidas = semana.Where(m => m.Cantidad < 0).Sum(m => m.Cantidad);
        var ventas = semana.Count(m => m.Tipo == TipoMovimiento.Venta);
        var otras = semana.Count(m => m.Cantidad < 0 && m.Tipo != TipoMovimiento.Venta);

        TextoEntradas.Text = "+" + Numeros.MostrarCantidad(entradas);
        TextoSalidas.Text = Numeros.MostrarCantidad(salidas);
        TextoSalidasDetalle.Text = ventas + otras == 0 ? "salidas esta semana"
            : $"salidas ({ventas} {(ventas == 1 ? "venta" : "ventas")}" + (otras > 0 ? $", {otras} {(otras == 1 ? "daño o ajuste" : "daños o ajustes")})" : ")");

        var vendido = -semana.Where(m => m.Tipo is TipoMovimiento.Venta or TipoMovimiento.Anulacion).Sum(m => m.Cantidad);
        if (vendido <= 0)
        {
            TextoDias.Text = "—";
            TextoDiasDetalle.Text = "sin ventas esta semana";
        }
        else if (_producto.Stock <= 0)
        {
            TextoDias.Text = "Agotado";
            TextoDiasDetalle.Text = "hay que pedir";
        }
        else
        {
            var dias = (int)Math.Floor(_producto.Stock / (vendido / 7m));
            TextoDias.Text = dias < 1 ? "< 1 día" : $"≈ {dias} {(dias == 1 ? "día" : "días")}";
            TextoDiasDetalle.Text = "alcanza al ritmo actual";
        }
    }

    // ───────────────────────────── Historial ─────────────────────────────

    internal enum ClaseMovimiento { Entrada, Salida, Conteo }

    private static bool EsConteo(MovimientoInventarioDto m) =>
        m.Tipo == TipoMovimiento.Ajuste && m.Nota?.StartsWith(PrefijoConteo, StringComparison.Ordinal) == true;

    /// <summary>
    /// Arma las filas del más reciente al más antiguo. "Quedó en" se calcula hacia atrás desde el inventario de hoy.
    /// </summary>
    private static List<FilaMovimiento> ArmarFilas(IReadOnlyList<MovimientoInventarioDto> movimientos, decimal stockHoy)
    {
        var filas = new List<FilaMovimiento>(movimientos.Count);
        var quedo = stockHoy;
        foreach (var m in movimientos)
        {
            filas.Add(ArmarFila(m, quedo));
            quedo -= m.Cantidad;
        }
        return filas;
    }

    private static FilaMovimiento ArmarFila(MovimientoInventarioDto m, decimal quedo)
    {
        var nota = m.Nota ?? "";
        string tipo, fondo, color, detalle;
        var clase = m.Cantidad >= 0 ? ClaseMovimiento.Entrada : ClaseMovimiento.Salida;
        var cantidad = FormatoCambio(m.Cantidad);
        var colorCantidad = m.Cantidad >= 0 ? "Exito" : "Rojo";

        switch (m.Tipo)
        {
            case TipoMovimiento.Venta:
                (tipo, fondo, color) = ("Venta", "Chip", "Texto");
                detalle = m.VentaId is { } v ? $"Venta #{v}" : "Venta";
                break;
            case TipoMovimiento.Anulacion:
                (tipo, fondo, color) = ("Venta anulada", "Chip", "TextoSuave");
                detalle = m.VentaId is { } a ? $"Se anuló la venta #{a}" : "Venta anulada";
                break;
            case TipoMovimiento.Compra:
                (tipo, fondo, color) = ("Llegó mercancía", "ExitoSuave", "Exito");
                detalle = nota;
                break;
            case TipoMovimiento.InventarioInicial:
                (tipo, fondo, color) = ("Inventario inicial", "ExitoSuave", "Exito");
                detalle = "Al crear el producto";
                break;
            case TipoMovimiento.Ajuste when EsConteo(m):
                (tipo, fondo, color) = ("Conteo físico", "Chip", "TextoSuave");
                clase = ClaseMovimiento.Conteo;
                detalle = $"Había {Numeros.MostrarCantidad(quedo - m.Cantidad)}, se contaron {Numeros.MostrarCantidad(quedo)}"
                          + Resto(nota, PrefijoConteo);
                cantidad = "= " + Numeros.MostrarCantidad(quedo);
                colorCantidad = "TextoSuave";
                break;
            case TipoMovimiento.Ajuste when nota.StartsWith(PrefijoPerdida, StringComparison.Ordinal):
                (tipo, fondo, color) = ("Daño o pérdida", "RojoSuave", "Rojo");
                detalle = Resto(nota, PrefijoPerdida).TrimStart(' ', '·');
                break;
            default:
                (tipo, fondo, color) = ("Ajuste", "AcentoMuySuave", "AcentoTexto");
                detalle = nota.Length > 0 ? nota : "Modificación del producto";
                break;
        }

        return new FilaMovimiento(
            m.FechaHora.ToLocalTime().ToString("dd/MM · h:mm tt", Colombia),
            tipo, Recurso(fondo), Recurso(color),
            cantidad, Recurso(colorCantidad),
            detalle, m.Usuario ?? "", Numeros.MostrarCantidad(quedo), clase);
    }

    /// <summary>Lo que escribió el usuario después de "Conteo físico: ".</summary>
    private static string Resto(string nota, string prefijo)
    {
        var resto = nota.Length > prefijo.Length ? nota[prefijo.Length..].TrimStart(':', ' ') : "";
        return resto.Length == 0 ? "" : " · " + resto;
    }

    private static string FormatoCambio(decimal cambio) =>
        (cambio > 0 ? "+" : "") + Numeros.MostrarCantidad(cambio);

    private static string Pesos(decimal valor) => "$ " + valor.ToString("N0", Colombia);

    private static Brush Recurso(string nombre) => (Brush)Application.Current.FindResource(nombre);

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Recurso("Exito");
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoEstado.Foreground = Recurso("Rojo");
        TextoEstado.Text = mensaje;
    }

    /// <summary>Un proveedor en la lista. La lista desplegable del tema muestra el texto de ToString.</summary>
    internal sealed record OpcionProveedor(int Id, string Nombre)
    {
        public override string ToString() => Nombre;
    }

    /// <summary>Una fila del historial, con los textos y colores listos para mostrar.</summary>
    internal sealed record FilaMovimiento(
        string Fecha, string Tipo, Brush Fondo, Brush Color,
        string Cantidad, Brush ColorCantidad,
        string Detalle, string Usuario, string QuedoEn, ClaseMovimiento Clase);
}
