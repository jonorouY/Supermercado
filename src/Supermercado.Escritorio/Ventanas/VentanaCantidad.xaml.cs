using System.Windows;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Pide una cantidad nueva para un producto del carrito (tecla F4 en la caja).</summary>
public partial class VentanaCantidad : Window
{
    public VentanaCantidad(string nombreProducto, decimal cantidadActual)
    {
        InitializeComponent();
        TextoProducto.Text = nombreProducto;
        CajaCantidad.Text = cantidadActual.ToString("0.###");
    }

    public decimal Cantidad { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaCantidad.Focus();
        CajaCantidad.SelectAll();
    }

    private void Aceptar_Click(object sender, RoutedEventArgs e)
    {
        if (!Numeros.IntentarLeerCantidad(CajaCantidad.Text, out var cantidad))
        {
            TextoError.Text = "Escriba una cantidad mayor que cero (máximo 3 decimales).";
            CajaCantidad.Focus();
            CajaCantidad.SelectAll();
            return;
        }

        Cantidad = cantidad;
        DialogResult = true;
    }
}
