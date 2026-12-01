using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Descuento a un producto de la venta (Ctrl+D en la caja): en porcentaje o en pesos. Muestra en vivo cuánto
/// se descuenta y en cuánto queda, y avisa si pasa del tope que el cajero puede dar sin autorización.
/// </summary>
public partial class VentanaDescuento : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    private readonly decimal _valorSinDescuento;
    private readonly decimal? _tope;

    /// <param name="linea">El producto del carrito.</param>
    /// <param name="tope">% máximo que el cajero da solo; null si quien vende es administrador (no tiene tope).</param>
    public VentanaDescuento(LineaCarrito linea, decimal? tope)
    {
        InitializeComponent();
        _valorSinDescuento = linea.ValorSinDescuento;
        _tope = tope;

        TextoProducto.Text = linea.Nombre;
        TextoValor.Text = linea.Cantidad == 1
            ? $"Vale {Pesos(_valorSinDescuento)}"
            : $"{linea.Cantidad:0.###} × {Pesos(linea.PrecioUnitario)} = {Pesos(_valorSinDescuento)}";

        if (linea.Descuento is { } actual)
        {
            OpcionValor.IsChecked = actual.Tipo == TipoDescuento.Valor;
            CajaValor.Text = actual.Tipo == TipoDescuento.Valor ? Numeros.MostrarPrecio(actual.Valor) : actual.Valor.ToString("0.##", Colombia);
            BotonQuitar.Visibility = Visibility.Visible;
        }
        Recalcular();
    }

    /// <summary>El descuento escrito. Null si se eligió quitarlo (ver <see cref="Quitar"/>).</summary>
    public DescuentoDto? Descuento { get; private set; }

    /// <summary>True si el cajero quitó el descuento que tenía el producto.</summary>
    public bool Quitar { get; private set; }

    private TipoDescuento Tipo => OpcionValor.IsChecked == true ? TipoDescuento.Valor : TipoDescuento.Porcentaje;

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F1:
                OpcionPorcentaje.IsChecked = true;
                break;
            case Key.F2:
                OpcionValor.IsChecked = true;
                break;
            case Key.F3 when BotonQuitar.Visibility == Visibility.Visible:
                Quitar_Click(sender, e);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Tipo_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
            return;
        TextoEtiqueta.Text = Tipo == TipoDescuento.Porcentaje ? "Porcentaje de descuento:" : "Descuento en pesos:";
        Recalcular();
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private void CajaValor_TextChanged(object sender, TextChangedEventArgs e) => Recalcular();

    /// <summary>Lee lo escrito. Devuelve null con el error si no sirve.</summary>
    private DescuentoDto? Leer(out string? error)
    {
        error = null;
        var texto = CajaValor.Text.Trim();
        if (texto.Length == 0)
        {
            error = "Escriba el descuento.";
            return null;
        }

        decimal valor;
        if (Tipo == TipoDescuento.Porcentaje)
        {
            var limpio = texto.Replace("%", "").Trim().Replace('.', ',');
            if (!decimal.TryParse(limpio, NumberStyles.AllowDecimalPoint, Colombia, out valor))
            {
                error = "Escriba un número, por ejemplo 10 o 12,5.";
                return null;
            }
        }
        else if (!Numeros.IntentarLeerDinero(texto, out valor))
        {
            error = "Escriba un valor en pesos, por ejemplo 2.000.";
            return null;
        }

        var descuento = new DescuentoDto(Tipo, valor);
        error = descuento.Revisar();
        if (error is null && descuento.Tipo == TipoDescuento.Valor && valor > _valorSinDescuento)
            error = $"El descuento no puede ser mayor que lo que vale el producto ({Pesos(_valorSinDescuento)}).";
        return error is null ? descuento : null;
    }

    /// <summary>Muestra en vivo cuánto se descuenta y si pasa del tope del cajero.</summary>
    private void Recalcular()
    {
        var descuento = Leer(out var error);
        var pesos = CalculadoraVenta.CalcularDescuento(_valorSinDescuento, descuento);
        TextoDescuento.Text = "-" + Pesos(pesos);
        TextoQueda.Text = Pesos(_valorSinDescuento - pesos);
        TextoError.Text = CajaValor.Text.Trim().Length == 0 ? "" : error ?? "";

        if (_tope is not { } tope)
        {
            TextoTope.Text = "";
            return;
        }
        var porcentaje = CalculadoraVenta.PorcentajeDescontado(_valorSinDescuento, pesos);
        TextoTope.Text = porcentaje > tope
            ? $"Es un descuento del {porcentaje:0.#} %: pasa de su tope ({tope:0.##} %). Un administrador debe autorizarlo."
            : $"Puede dar hasta {tope:0.##} % sin autorización.";
        TextoTope.Foreground = porcentaje > tope ? System.Windows.Media.Brushes.DarkOrange : System.Windows.Media.Brushes.DimGray;
    }

    private void Aplicar_Click(object sender, RoutedEventArgs e)
    {
        var descuento = Leer(out var error);
        if (descuento is null)
        {
            TextoError.Text = error;
            CajaValor.Focus();
            CajaValor.SelectAll();
            return;
        }

        Descuento = descuento;
        DialogResult = true;
    }

    private void Quitar_Click(object sender, RoutedEventArgs e)
    {
        Quitar = true;
        DialogResult = true;
    }

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);
}
