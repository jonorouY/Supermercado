using Supermercado.Escritorio.Servicios;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Descuento a un producto de la venta (Ctrl+D en la caja): en porcentaje o en pesos, escrito o con un descuento rápido.
/// Muestra en vivo cuánto se descuenta y en cuánto queda, si sigue por encima del costo y si pasa del tope del cajero.
/// </summary>
public partial class VentanaDescuento : Window
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");
    private static readonly decimal[] Rapidos = [5m, 10m, 15m, 20m];

    private readonly decimal _valorSinDescuento;
    private readonly decimal _costo;
    private readonly decimal? _tope;

    /// <param name="linea">El producto del carrito.</param>
    /// <param name="tope">% máximo que el cajero da solo; null si no tiene tope (administrador o con permiso).</param>
    /// <param name="subtitulo">Por ejemplo "Venta 1 · línea 5".</param>
    public VentanaDescuento(LineaCarrito linea, decimal? tope, string? subtitulo = null)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaValor, () => Tipo == TipoDescuento.Valor);
        _valorSinDescuento = linea.ValorSinDescuento;
        _costo = Math.Round(linea.Producto.Costo * linea.Cantidad, 0);
        _tope = tope;

        TextoSubtitulo.Text = subtitulo ?? "";
        TextoProducto.Text = linea.Nombre;
        TextoDetalle.Text = linea.Cantidad == 1
            ? $"Código {linea.CodigoBarras}" + (AjustesPrograma.CobraIva ? $" · IVA {linea.PorcentajeIva:0.##} %" : "") + $" · Precio unidad {Pesos(linea.PrecioUnitario)}"
            : $"Código {linea.CodigoBarras} · {linea.Cantidad.ToString("0.###", Colombia)} × {Pesos(linea.PrecioUnitario)}";
        TextoVale.Text = Pesos(_valorSinDescuento);

        foreach (var porcentaje in Rapidos)
        {
            var boton = new Button { Style = (Style)FindResource("BotonRapido"), Content = $"{porcentaje:0} %", Tag = porcentaje };
            boton.Click += (_, _) => PonerPorcentaje(porcentaje);
            PanelRapidos.Children.Add(boton);
        }

        if (linea.Descuento is { } actual)
        {
            OpcionValor.IsChecked = actual.Tipo == TipoDescuento.Valor;
            CajaValor.Text = actual.Tipo == TipoDescuento.Valor ? Numeros.MostrarPrecio(actual.Valor) : actual.Valor.ToString("0.##", Colombia);
            BotonQuitar.Visibility = Visibility.Visible;
            AtajoQuitar.Text = "F3";
            AtajoQuitarTexto.Text = " quitar descuento      ";
        }
        MostrarTipo();
        Recalcular();
    }

    /// <summary>El descuento escrito. Null si se eligió quitarlo (ver <see cref="Quitar"/>).</summary>
    public DescuentoDto? Descuento { get; private set; }

    /// <summary>True si el cajero quitó el descuento que tenía el producto.</summary>
    public bool Quitar { get; private set; }

    private TipoDescuento Tipo => OpcionValor.IsChecked == true ? TipoDescuento.Valor : TipoDescuento.Porcentaje;

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F1: OpcionPorcentaje.IsChecked = true; break;
            case Key.F2: OpcionValor.IsChecked = true; break;
            case Key.F3 when BotonQuitar.Visibility == Visibility.Visible: Quitar_Click(sender, e); break;
            case Key.Enter: Aplicar(); break;
            case Key.Escape: DialogResult = false; break;
            default: return;
        }
        e.Handled = true;
    }

    private void Tipo_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
            return;
        MostrarTipo();
        if (Tipo == TipoDescuento.Porcentaje && Numeros.IntentarLeerPrecio(CajaValor.Text, out var pesos))
            CajaValor.Text = pesos.ToString("0.##", Colombia);
        else if (Tipo == TipoDescuento.Valor && decimal.TryParse(CajaValor.Text.Replace("%", "").Trim().Replace('.', ','),
            NumberStyles.AllowDecimalPoint, Colombia, out pesos))
            CajaValor.Text = Numeros.MostrarPrecio(pesos);
        Recalcular();
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private void MostrarTipo()
    {
        var porcentaje = Tipo == TipoDescuento.Porcentaje;
        TextoEtiqueta.Text = porcentaje ? "Porcentaje de descuento" : "Descuento en pesos";
        TextoSufijo.Visibility = porcentaje ? Visibility.Visible : Visibility.Collapsed;
        TextoPrefijo.Visibility = porcentaje ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PonerPorcentaje(decimal porcentaje)
    {
        OpcionPorcentaje.IsChecked = true;
        CajaValor.Text = porcentaje.ToString("0.##", Colombia);
        CajaValor.Focus();
        CajaValor.CaretIndex = CajaValor.Text.Length;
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

    /// <summary>Muestra en vivo cuánto se descuenta, si sigue por encima del costo y si pasa del tope del cajero.</summary>
    private void Recalcular()
    {
        var descuento = Leer(out var error);
        var pesos = CalculadoraVenta.CalcularDescuento(_valorSinDescuento, descuento);
        var queda = _valorSinDescuento - pesos;
        TextoDescuento.Text = "-" + Pesos(pesos);
        TextoQueda.Text = Pesos(queda);
        TextoError.Text = CajaValor.Text.Trim().Length == 0 ? "" : error ?? "";

        // Por encima o por debajo del costo.
        var bajoCosto = _costo > 0 && queda < _costo;
        BordeCosto.Background = (Brush)FindResource(bajoCosto ? "RojoSuave" : "ExitoSuave");
        TextoCosto.Foreground = (Brush)FindResource(bajoCosto ? "Rojo" : "Exito");
        TextoCosto.Text = _costo <= 0 ? "✓ El producto no tiene costo registrado."
            : bajoCosto ? $"⚠ Queda por debajo del costo ({Pesos(_costo)}): se pierde {Pesos(_costo - queda)} en esta venta."
            : $"✓ Sigue por encima del costo ({Pesos(_costo)}).";

        // Tope del cajero.
        var porcentaje = CalculadoraVenta.PorcentajeDescontado(_valorSinDescuento, pesos);
        if (_tope is not { } tope)
        {
            TextoTope.Text = "";
            TextoTope.Visibility = Visibility.Collapsed;
        }
        else
        {
            TextoTope.Visibility = Visibility.Visible;
            TextoTope.Text = porcentaje > tope
                ? $"Es un descuento del {porcentaje:0.#} %: pasa de su tope ({tope:0.##} %). Un administrador debe autorizarlo."
                : $"Puede dar hasta {tope:0.##} % sin autorización.";
            TextoTope.Foreground = (Brush)FindResource(porcentaje > tope ? "Rojo" : "TextoSuave");
        }

        // El descuento rápido que coincide se pone negro.
        foreach (var boton in PanelRapidos.Children.OfType<Button>())
        {
            var escogido = descuento is { Tipo: TipoDescuento.Porcentaje } d && d.Valor == (decimal)boton.Tag;
            boton.Background = (Brush)FindResource(escogido ? "Oscuro" : "Chip");
            boton.Foreground = escogido ? Brushes.White : (Brush)FindResource("Texto");
        }
    }

    private void Aplicar_Click(object sender, RoutedEventArgs e) => Aplicar();

    private void Aplicar()
    {
        var descuento = Leer(out var error);
        if (descuento is null)
        {
            System.Media.SystemSounds.Beep.Play();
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

    private void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static string Pesos(decimal valor) => "$ " + valor.ToString("N0", Colombia);
}
