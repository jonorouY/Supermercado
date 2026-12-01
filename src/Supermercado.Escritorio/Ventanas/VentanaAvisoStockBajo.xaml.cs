using System.Media;
using System.Windows;
using Supermercado.Contratos.Productos;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Alerta que ve el administrador al entrar a la caja cuando hay productos en su stock mínimo.
/// "Ver en productos" abre F8 mostrando solo esos productos.
/// </summary>
public partial class VentanaAvisoStockBajo : Window
{
    public VentanaAvisoStockBajo(IReadOnlyList<ProductoDto> productos)
    {
        InitializeComponent();
        TextoTitulo.Text = productos.Count == 1 ? "1 producto por pedir" : $"{productos.Count} productos por pedir";
        TablaProductos.ItemsSource = productos.Select(p => new
        {
            p.Nombre,
            Stock = p.Stock.ToString("0.###"),
            Minimo = p.StockMinimo.ToString("0.###"),
        }).ToList();
    }

    /// <summary>True si eligió ver la lista en Administrar productos.</summary>
    public bool VerEnProductos { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SystemSounds.Exclamation.Play();
        BotonVer.Focus();
    }

    private void Ver_Click(object sender, RoutedEventArgs e)
    {
        VerEnProductos = true;
        DialogResult = true;
    }
}
