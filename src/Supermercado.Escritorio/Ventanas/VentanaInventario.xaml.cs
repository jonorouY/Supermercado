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
/// Inventario de un producto (tecla F3 en Administrar productos): registrar mercancía que llegó,
/// corregir con un conteo físico o descontar daños y pérdidas, y ver el historial de movimientos.
/// Los cambios se envían como cantidades relativas, así no se pisan las ventas de las otras cajas.
/// </summary>
public partial class VentanaInventario : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly ClienteApi _api;
    private ProductoDto _producto;
    private bool _ocupado;

    public VentanaInventario(ClienteApi api, ProductoDto producto)
    {
        InitializeComponent();
        _api = api;
        _producto = producto;
        MostrarProducto();
    }

    /// <summary>True si se registró algún movimiento (la lista de productos se actualiza).</summary>
    public bool HuboCambios { get; private set; }

    private enum Modo { Compra, Conteo, Perdida }

    private Modo ModoActual =>
        OpcionConteo.IsChecked == true ? Modo.Conteo
        : OpcionPerdida.IsChecked == true ? Modo.Perdida
        : Modo.Compra;

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ActualizarEtiquetas();
        CajaCantidad.Focus();
        await CargarAsync();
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
            case Key.Enter:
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

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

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
            TablaMovimientos.ItemsSource = movimientos.Select(m => new FilaMovimiento(m)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar el inventario: " + ex.Message);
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

            var datos = new AjusteStockDto(cambio, modo == Modo.Compra ? TipoMovimiento.Compra : TipoMovimiento.Ajuste,
                ArmarNota(modo, CajaNota.Text));
            _producto = await _api.AjustarStockAsync(_producto.Id, datos);
            HuboCambios = true;

            MostrarProducto();
            LimpiarFormulario();
            await CargarAsync();
            MostrarInfo($"Listo: {FormatoCambio(cambio)}. Inventario actual: {Numeros.MostrarCantidad(_producto.Stock)}.");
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

    /// <summary>La nota que queda en el historial. Conteo y pérdida llevan su motivo adelante.</summary>
    private static string? ArmarNota(Modo modo, string? texto)
    {
        var nota = (texto ?? "").Trim();
        var prefijo = modo switch
        {
            Modo.Conteo => "Conteo físico",
            Modo.Perdida => "Daño o pérdida",
            _ => null,
        };

        var completa = prefijo is null ? nota
            : nota.Length == 0 ? prefijo
            : $"{prefijo}: {nota}";

        if (completa.Length == 0)
            return null;
        return completa.Length <= AjusteStockDto.MaximoNota ? completa : completa[..AjusteStockDto.MaximoNota];
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private void MostrarProducto()
    {
        TextoProducto.Text = $"{_producto.Nombre}   ({_producto.CodigoBarras})";
        TextoStock.Text = "Inventario actual: " + Numeros.MostrarCantidad(_producto.Stock);
        TextoStock.Foreground = _producto.Stock < 0 ? Brushes.Firebrick : Brushes.Black;
        ActualizarVistaPrevia();
    }

    private void ActualizarEtiquetas()
    {
        if (EtiquetaCantidad is null)
            return; // todavía se está construyendo la ventana

        EtiquetaCantidad.Text = ModoActual switch
        {
            Modo.Conteo => "Cuántas hay (contadas):",
            Modo.Perdida => "Cantidad dañada o perdida:",
            _ => "Cantidad que llegó:",
        };
        ActualizarVistaPrevia();
    }

    /// <summary>Muestra en qué quedará el inventario mientras se escribe.</summary>
    private void ActualizarVistaPrevia()
    {
        if (TextoResultado is null || CajaCantidad is null)
            return;

        var modo = ModoActual;
        var valido = modo == Modo.Conteo
            ? Numeros.IntentarLeerStock(CajaCantidad.Text, out var escrito) && escrito >= 0
            : Numeros.IntentarLeerCantidad(CajaCantidad.Text, out escrito);
        if (!valido)
        {
            TextoResultado.Text = "";
            return;
        }

        var cambio = modo switch
        {
            Modo.Conteo => escrito - _producto.Stock,
            Modo.Perdida => -escrito,
            _ => escrito,
        };
        var quedara = _producto.Stock + cambio;
        TextoResultado.Text = cambio == 0
            ? "Coincide con el inventario: no hay nada que corregir."
            : $"Cambio: {FormatoCambio(cambio)}   →   quedará en {Numeros.MostrarCantidad(quedara)}";
    }

    private void LimpiarFormulario()
    {
        CajaCantidad.Clear();
        CajaNota.Clear();
        TextoResultado.Text = "";
    }

    private static string FormatoCambio(decimal cambio) =>
        (cambio > 0 ? "+" : "") + Numeros.MostrarCantidad(cambio);

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Brushes.Black;
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoEstado.Foreground = Brushes.Firebrick;
        TextoEstado.Text = mensaje;
    }

    /// <summary>Una fila del historial, con los textos listos para mostrar.</summary>
    public sealed record FilaMovimiento(MovimientoInventarioDto Movimiento)
    {
        public string Fecha => Movimiento.FechaHora.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", Colombia);

        public string Tipo => Movimiento.Tipo switch
        {
            TipoMovimiento.InventarioInicial => "Inventario inicial",
            TipoMovimiento.Compra => "Llegó mercancía",
            TipoMovimiento.Ajuste => "Ajuste",
            TipoMovimiento.Venta => "Venta",
            TipoMovimiento.Anulacion => "Venta anulada",
            _ => Movimiento.Tipo.ToString(),
        };

        public string Cantidad => FormatoCambio(Movimiento.Cantidad);

        public string Detalle => Movimiento.VentaId is { } venta
            ? $"Venta #{venta}" + (string.IsNullOrWhiteSpace(Movimiento.Nota) ? "" : " · " + Movimiento.Nota)
            : Movimiento.Nota ?? "";
    }
}
