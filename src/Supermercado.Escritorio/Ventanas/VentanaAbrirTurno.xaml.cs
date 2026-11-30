using System.Net.Http;
using System.Windows;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Al empezar, el cajero escribe con cuánto dinero (base) arranca la caja.</summary>
public partial class VentanaAbrirTurno : Window
{
    private readonly ClienteApi _api;
    private readonly int _numeroCaja;
    private bool _ocupado;

    public VentanaAbrirTurno(ClienteApi api, int numeroCaja, UsuarioDto usuario)
    {
        InitializeComponent();
        _api = api;
        _numeroCaja = numeroCaja;
        TextoDetalle.Text = $"Caja {numeroCaja}  ·  {usuario.Nombre}";

        // El administrador puede entrar sin turno, solo para administrar productos y usuarios.
        if (usuario.Rol == Rol.Administrador)
            BotonCancelar.Content = "Entrar sin turno (Esc)";
    }

    public TurnoDto? Turno { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e) => CajaBase.Focus();

    private async void Abrir_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado)
            return;

        TextoError.Text = "";
        if (string.IsNullOrWhiteSpace(CajaBase.Text) || !Numeros.IntentarLeerPrecio(CajaBase.Text, out var baseInicial))
        {
            Error("Escriba la base, por ejemplo 100000 o 100.000. Si no hay dinero, escriba 0.");
            return;
        }

        var datos = new AbrirTurnoDto(_numeroCaja, baseInicial);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            Error(string.Join("\n", errores.Values.SelectMany(v => v)));
            return;
        }

        _ocupado = true;
        BotonAbrir.IsEnabled = false;
        try
        {
            Turno = await _api.AbrirTurnoAsync(datos);
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            Error(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor. Intente de nuevo.");
        }
        finally
        {
            _ocupado = false;
            BotonAbrir.IsEnabled = true;
        }
    }

    private void Error(string mensaje)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        CajaBase.Focus();
        CajaBase.SelectAll();
    }
}
