using Supermercado.Movil.Paginas;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil;

public partial class App : Application
{
    /// <summary>La conexión con el servidor (una sola para toda la app).</summary>
    public static ClienteMovil Api { get; } = new(new AlmacenMovil());

    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Light; // los colores Afin son claros, como la caja
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new PaginaArranque()) { Title = "Afin POS" };

    /// <summary>Cambia la pantalla completa (sin "volver atrás" a la anterior).</summary>
    public static void Mostrar(Page pagina)
    {
        if (Current?.Windows.FirstOrDefault() is { } ventana)
        {
            ventana.Page = pagina;
            if (pagina is PaginaConexion or PaginaIngreso)
                BarraMovil.AjustarBarraDeEstado(true);
        }
    }

    /// <summary>
    /// A dónde ir según el servidor y la sesión guardados.
    /// </summary>
    public static async Task IrAlInicioAsync()
    {
        if (Api.Servidor is null && !await Api.CargarServidorAsync())
            Mostrar(new PaginaConexion());
        else if (Api.Usuario is not { } usuario || AccesoMovil.MotivoSinAcceso(usuario) is not null)
            Mostrar(new PaginaIngreso());
        else
            Mostrar(new AppShell(usuario));
    }

    /// <summary>Sale de la sesión y vuelve a la pantalla de ingreso.</summary>
    public static async Task SalirAsync()
    {
        await Api.SalirAsync();
        Mostrar(new PaginaIngreso());
    }
}
