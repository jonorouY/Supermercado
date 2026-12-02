using System.Windows.Input;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Una página que se muestra dentro de la ventana principal, en lugar de la pantalla de venta
/// (Ventas del turno, Productos, Usuarios). El menú lateral y la barra de abajo siguen a la vista.
/// </summary>
public interface IPagina
{
    /// <summary>
    /// La página recibe primero cada tecla. Devuelve true si la usó (decide sin esperar: el trabajo largo
    /// sigue por su cuenta); si no, la ventana principal hace lo
    /// suyo (por ejemplo, Esc vuelve a la venta).
    /// </summary>
    bool ManejarTecla(KeyEventArgs e);

    /// <summary>False si hay cambios sin guardar y la persona prefiere quedarse.</summary>
    bool PuedeSalir();

    /// <summary>Se llama al salir de la página (para detener lo que esté corriendo).</summary>
    void AlSalir();

    /// <summary>Pone el cursor donde se empieza a trabajar en la página.</summary>
    void Enfocar();
}
