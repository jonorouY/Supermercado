using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil;

public partial class AppShell : Shell
{
    public AppShell(UsuarioDto usuario)
    {
        InitializeComponent();
        if (!AccesoMovil.PuedeVerReportes(usuario))
        {
            Pestanas.CurrentItem = Productos;
            Pestanas.Items.Remove(Ventas);
            Pestanas.Items.Remove(Cierres);
        }
    }
}
