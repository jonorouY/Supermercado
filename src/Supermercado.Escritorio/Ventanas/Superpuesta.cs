using System.Windows;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Para las ventanas que se ven como una tarjeta blanca sobre la caja oscurecida (Cobrar, Categorías...):
/// la ventana, transparente y sin bordes, se pone justo encima de la ventana dueña y del mismo tamaño.
/// </summary>
public static class Superpuesta
{
    /// <summary>Llamar en SourceInitialized de la ventana.</summary>
    public static void CubrirDueno(Window ventana)
    {
        if (ventana.Owner is not { } dueno)
        {
            ventana.WindowState = WindowState.Maximized;
            return;
        }
        ventana.WindowStartupLocation = WindowStartupLocation.Manual;
        if (dueno.WindowState == WindowState.Maximized)
        {
            // Se pone en la pantalla de la dueña y se maximiza ahí.
            ventana.Left = dueno.RestoreBounds.Left;
            ventana.Top = dueno.RestoreBounds.Top;
            ventana.Width = Math.Max(dueno.RestoreBounds.Width, 400);
            ventana.Height = Math.Max(dueno.RestoreBounds.Height, 300);
            ventana.WindowState = WindowState.Maximized;
        }
        else
        {
            ventana.Left = dueno.Left;
            ventana.Top = dueno.Top;
            ventana.Width = dueno.ActualWidth;
            ventana.Height = dueno.ActualHeight;
        }
    }
}
