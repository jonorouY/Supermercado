using System.Windows;
using System.Windows.Controls;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Pide cuánto dinero entregó el cliente y muestra el cambio (tecla F12 en la caja).
/// Si se deja vacío, se asume que pagó exacto.
/// </summary>
public partial class VentanaCobro : Window
{
    private readonly decimal _total;

    public VentanaCobro(decimal total)
    {
        InitializeComponent();
        _total = total;
        TextoTotal.Text = total.ToString("C0");
        MostrarCambio();
    }

    /// <summary>Dinero que entregó el cliente.</summary>
    public decimal Recibido { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaRecibido.Focus();

    private void CajaRecibido_TextChanged(object sender, TextChangedEventArgs e) => MostrarCambio();

    private void MostrarCambio()
    {
        TextoError.Text = "";
        if (!LeerRecibido(out var recibido))
        {
            TextoCambio.Text = "-";
            return;
        }

        var cambio = CalculadoraVenta.CalcularCambio(_total, recibido);
        TextoCambio.Text = cambio >= 0 ? cambio.ToString("C0") : "Falta " + (-cambio).ToString("C0");
        TextoCambio.Foreground = cambio >= 0 ? System.Windows.Media.Brushes.DarkGreen : System.Windows.Media.Brushes.Firebrick;
    }

    private bool LeerRecibido(out decimal recibido)
    {
        if (string.IsNullOrWhiteSpace(CajaRecibido.Text))
        {
            recibido = _total;
            return true;
        }
        return Numeros.IntentarLeerDinero(CajaRecibido.Text, out recibido);
    }

    private void Cobrar_Click(object sender, RoutedEventArgs e)
    {
        if (!LeerRecibido(out var recibido))
        {
            TextoError.Text = "Escriba el valor recibido, por ejemplo 50000.";
            CajaRecibido.Focus();
            CajaRecibido.SelectAll();
            return;
        }

        if (recibido < _total)
        {
            TextoError.Text = "El dinero recibido no alcanza para el total.";
            CajaRecibido.Focus();
            CajaRecibido.SelectAll();
            return;
        }

        Recibido = recibido;
        DialogResult = true;
    }
}
