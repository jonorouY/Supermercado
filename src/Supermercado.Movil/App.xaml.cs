using Supermercado.Contratos.Usuarios;
using Supermercado.Movil.Paginas;
using Supermercado.Movil.Servicios;

namespace Supermercado.Movil;

public partial class App : Application
{
    /// <summary>La conexión con el servidor (una sola para toda la app).</summary>
    public static ClienteMovil Api { get; } = new();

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
            ventana.Page = pagina;
    }

    /// <summary>
    /// A dónde ir según lo que haya guardado: sin servidor → conectar; sin sesión → ingresar; con sesión → reportes.
    /// </summary>
    public static async Task IrAlInicioAsync()
    {
        if (Api.Servidor is null && !await Api.CargarServidorAsync())
            Mostrar(new PaginaConexion());
        else if (Api.Usuario is null || MotivoSinAcceso(Api.Usuario) is not null)
            Mostrar(new PaginaIngreso());
        else
            Mostrar(new AppShell());
    }

    /// <summary>
    /// Qué le impide a este usuario usar la app, o null si puede. Por ahora la app solo tiene reportes.
    /// </summary>
    public static string? MotivoSinAcceso(UsuarioDto usuario)
    {
        if (usuario.DebeCambiarClave)
            return "Debe cambiar su contraseña antes de usar la app. Hágalo al ingresar en una caja.";
        if (!usuario.Puede(Permiso.Reportes))
            return "Por ahora la app tiene los reportes, y su usuario no tiene permiso para verlos.\n\n" +
                   "Un administrador se lo puede dar en la caja: Usuarios → su usuario → permiso «Reportes».";
        return null;
    }

    /// <summary>Sale de la sesión y vuelve a la pantalla de ingreso.</summary>
    public static async Task SalirAsync()
    {
        await Api.SalirAsync();
        Mostrar(new PaginaIngreso());
    }
}
