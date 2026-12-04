using System.Globalization;
using System.Windows.Controls;

namespace Supermercado.Escritorio.Caja;

/// <summary>Mantiene los separadores de miles en el texto que se escribe, selecciona y copia.</summary>
internal static class FormatoMonto
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    public static void AlEditar(TextBox caja, Func<bool>? enPesos = null)
    {
        var anterior = caja.Text;
        caja.TextChanged += (sender, e) =>
        {
            var original = caja.Text;
            if (caja.IsReadOnly || enPesos?.Invoke() == false)
            {
                anterior = original;
                return;
            }

            var entrada = original;
            // Al editar un dígito, los puntos anteriores pueden quedar entre grupos incompletos.
            if (anterior.Contains('.') && Numeros.IntentarLeerPrecio(anterior, out _) && e.Changes.Count == 1 &&
                e.Changes.Single() is { AddedLength: <= 1, RemovedLength: <= 1 } && !original.EndsWith('.'))
            {
                entrada = original.Replace(".", "");
            }

            anterior = original;
            if (!Numeros.IntentarLeerPrecio(entrada, out var valor))
                return;

            var coma = entrada.IndexOf(',');
            var entero = decimal.Truncate(valor).ToString("N0", Colombia);
            var formato = coma < 0 ? entero : entero + entrada[coma..].Replace(" ", "").Replace("$", "");
            if (formato == original)
                return;

            var posicion = original[..caja.CaretIndex].Count(EsParteDelMonto);
            caja.SetCurrentValue(TextBox.TextProperty, formato);
            var cursor = 0;
            while (posicion > 0 && cursor < formato.Length)
            {
                if (EsParteDelMonto(formato[cursor++]))
                    posicion--;
            }
            caja.CaretIndex = cursor;
        };
    }

    private static bool EsParteDelMonto(char caracter) => char.IsAsciiDigit(caracter) || caracter == ',';
}
