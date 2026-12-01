using System.Net.Http;
using System.Windows;
using Supermercado.Contratos.Proveedores;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Crear o modificar un proveedor.</summary>
public partial class VentanaEditarProveedor : Window
{
    private readonly ClienteApi _api;
    private readonly ProveedorDto? _existente;
    private bool _guardando;

    public VentanaEditarProveedor(ClienteApi api, ProveedorDto? existente)
    {
        InitializeComponent();
        _api = api;
        _existente = existente;
        Title = TextoTitulo.Text = existente is null ? "Nuevo proveedor" : "Modificar proveedor";
        if (existente is not null)
        {
            CajaNombre.Text = existente.Nombre;
            CajaNit.Text = existente.Nit ?? "";
            CajaTelefono.Text = existente.Telefono ?? "";
            CajaContacto.Text = existente.Contacto ?? "";
            CajaDias.Text = existente.DiasVisita ?? "";
            CajaNotas.Text = existente.Notas ?? "";
        }
    }

    public ProveedorDto? Guardado { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaNombre.Focus();
        CajaNombre.SelectAll();
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_guardando)
            return;
        var datos = new GuardarProveedorDto(CajaNombre.Text, CajaNit.Text, CajaTelefono.Text, CajaContacto.Text,
            CajaDias.Text, CajaNotas.Text);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            TextoError.Text = string.Join("\n", errores.Values.SelectMany(v => v));
            return;
        }

        _guardando = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            Guardado = await _api.GuardarProveedorAsync(_existente?.Id, datos);
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            TextoError.Text = ex.Errores.Count > 0 ? string.Join("\n", ex.Errores.Values.SelectMany(v => v)) : ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TextoError.Text = "No se pudo conectar con el servidor: " + ex.Message;
        }
        finally
        {
            _guardando = false;
            BotonGuardar.IsEnabled = true;
        }
    }
}
