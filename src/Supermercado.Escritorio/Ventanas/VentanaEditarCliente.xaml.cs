using System.Net.Http;
using System.Windows;
using Supermercado.Contratos.Clientes;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Caja;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>Crear o modificar un cliente.</summary>
public partial class VentanaEditarCliente : Window
{
    private sealed record OpcionTipo(TipoDocumento Tipo, string Texto);

    private readonly ClienteApi _api;
    private readonly ClienteDto? _existente;
    private readonly bool _puedeCambiarCupo;
    private bool _guardando;

    /// <param name="textoInicial">
    /// Lo que se escribió en la búsqueda: si son números, se pone como documento; si no, como nombre.
    /// </param>
    /// <param name="puedeCambiarCupo">Solo un administrador cambia el cupo de crédito; para el cajero se ve pero no se edita.</param>
    public VentanaEditarCliente(ClienteApi api, ClienteDto? existente, string? textoInicial = null, bool puedeCambiarCupo = false)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaCupo);
        _api = api;
        _existente = existente;
        _puedeCambiarCupo = puedeCambiarCupo;
        CajaCupo.Text = Numeros.MostrarPrecio(existente?.CupoCredito ?? 0);
        CajaCupo.IsReadOnly = !puedeCambiarCupo;
        TextoCupo.Text = (puedeCambiarCupo ? "Pasarlo pide clave de administrador." : "Solo un administrador lo cambia.") +
                         (existente is { Saldo: > 0 } ? $" Hoy debe {existente.Saldo:C0}." : "");

        var tipos = Enum.GetValues<TipoDocumento>().Select(t => new OpcionTipo(t, $"{t.Nombre()} ({t.Sigla()})")).ToList();
        ListaTipo.ItemsSource = tipos;
        ListaTipo.SelectedItem = tipos.First(t => t.Tipo == (existente?.TipoDocumento ?? TipoDocumento.CedulaCiudadania));

        if (existente is null)
        {
            Title = TextoTitulo.Text = "Nuevo cliente";
            var texto = textoInicial?.Trim() ?? "";
            var limpio = GuardarClienteDto.LimpiarDocumento(texto);
            if (limpio.Length > 0 && limpio.All(c => char.IsAsciiDigit(c) || c == '-'))
                CajaNumero.Text = texto;
            else
                CajaNombre.Text = texto;
        }
        else
        {
            Title = TextoTitulo.Text = "Modificar cliente";
            CajaNumero.Text = existente.NumeroDocumento;
            CajaNombre.Text = existente.Nombre;
            CajaTelefono.Text = existente.Telefono ?? "";
            CajaCorreo.Text = existente.Correo ?? "";
            CajaDireccion.Text = existente.Direccion ?? "";
        }
    }

    /// <summary>El cliente tal como quedó guardado.</summary>
    public ClienteDto? Guardado { get; private set; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var primero = CajaNumero.Text.Length == 0 ? CajaNumero : CajaNombre;
        primero.Focus();
        primero.SelectAll();
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_guardando)
            return;

        var datos = new GuardarClienteDto(
            (ListaTipo.SelectedItem as OpcionTipo)?.Tipo ?? TipoDocumento.CedulaCiudadania,
            CajaNumero.Text, CajaNombre.Text, CajaTelefono.Text, CajaCorreo.Text, CajaDireccion.Text, null);

        if (_puedeCambiarCupo)
        {
            if (!Numeros.IntentarLeerDinero(CajaCupo.Text.Trim().Length == 0 ? "0" : CajaCupo.Text, out var cupo))
            {
                TextoError.Text = "Escriba el cupo en números, por ejemplo 200000 (0 si no se le fía sin clave).";
                CajaCupo.Focus();
                return;
            }
            datos = datos with { CupoCredito = cupo };
        }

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
            Guardado = await _api.GuardarClienteAsync(_existente?.Id, datos);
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
