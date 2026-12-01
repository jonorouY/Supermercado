using System.Windows;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Pide un texto corto (por ejemplo, el motivo para anular una venta).</summary>
public partial class VentanaTexto : Window
{
    private readonly int _minimo;

    public VentanaTexto(string titulo, string pregunta, int minimo, int maximo)
    {
        InitializeComponent();
        Title = titulo;
        TextoPregunta.Text = pregunta;
        CajaTexto.MaxLength = maximo;
        _minimo = minimo;
    }

    public string Texto { get; private set; } = "";

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaTexto.Focus();

    private void Aceptar_Click(object sender, RoutedEventArgs e)
    {
        var texto = CajaTexto.Text.Trim();
        if (texto.Length < _minimo)
        {
            TextoError.Text = $"Escriba al menos {_minimo} letras.";
            CajaTexto.Focus();
            return;
        }

        Texto = texto;
        DialogResult = true;
    }
}
