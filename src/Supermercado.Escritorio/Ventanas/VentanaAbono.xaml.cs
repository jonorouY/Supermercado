using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// El cliente paga parte o todo lo que debe por fiado. El abono entra en el turno abierto de esta caja:
/// si es en efectivo, suma a la caja en el cierre.
/// </summary>
public partial class VentanaAbono : Window
{
    private readonly ClienteApi _api;
    private readonly ClienteDto _cliente;
    private readonly int _numeroCaja;
    private readonly List<RadioButton> _medios = [];
    private decimal _saldo;
    private bool _guardando;

    public VentanaAbono(ClienteApi api, ClienteDto cliente, int numeroCaja)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaValor);
        _api = api;
        _cliente = cliente;
        _numeroCaja = numeroCaja;
        TextoCliente.Text = $"{cliente.Nombre} · {cliente.Documento}";
        MostrarSaldo(cliente.Saldo, cliente.CupoCredito);

        foreach (var medio in MetodosPago.ParaAbonos)
        {
            var boton = new RadioButton
            {
                Content = medio == MetodoPago.Transferencia ? "Transferencia" : medio.Nombre().Split(' ')[0],
                Tag = medio,
                GroupName = "Medio",
                Style = (Style)FindResource("FiltroBloque"),
                IsChecked = medio == MetodoPago.Efectivo,
            };
            _medios.Add(boton);
            PanelMedios.Children.Add(boton);
        }
    }

    /// <summary>La cuenta del cliente después del abono (null si no se registró).</summary>
    public EstadoCreditoDto? Resultado { get; private set; }

    private void MostrarSaldo(decimal saldo, decimal cupo)
    {
        _saldo = saldo;
        TextoSaldo.Text = saldo.ToString("C0");
        TextoCupo.Text = $"Cupo de crédito: {cupo:C0}";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaValor.Focus();
        // El saldo de la lista puede estar viejo (otra caja pudo fiarle o recibir un abono).
        try
        {
            var estado = await _api.EstadoCreditoAsync(_cliente.Id);
            MostrarSaldo(estado.Saldo, estado.Cupo);
            if (estado.Saldo <= 0)
                TextoError.Text = $"{_cliente.Nombre} no debe nada.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            TextoError.Text = "No se pudo consultar lo que debe: " + ex.Message;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F2)
        {
            e.Handled = true;
            Todo_Click(this, new RoutedEventArgs());
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void Todo_Click(object sender, RoutedEventArgs e)
    {
        if (_saldo > 0)
            CajaValor.Text = Numeros.MostrarPrecio(_saldo);
        CajaValor.Focus();
        CajaValor.SelectAll();
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_guardando)
            return;
        if (!Numeros.IntentarLeerDinero(CajaValor.Text, out var valor) || valor <= 0)
        {
            Error("Escriba cuánto abona, por ejemplo 20000.");
            return;
        }
        if (valor > _saldo)
        {
            Error($"{_cliente.Nombre} debe {_saldo:C0}. No puede abonar más de eso.");
            return;
        }

        var medio = (MetodoPago)_medios.First(m => m.IsChecked == true).Tag;
        var abono = new RegistrarAbonoDto(valor, medio, _numeroCaja, string.IsNullOrWhiteSpace(CajaNota.Text) ? null : CajaNota.Text.Trim());
        if (abono.Validar() is { Count: > 0 } errores)
        {
            Error(string.Join("\n", errores.Values.SelectMany(v => v)));
            return;
        }

        _guardando = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            Resultado = await _api.RegistrarAbonoAsync(_cliente.Id, abono);
            DialogResult = true;
        }
        catch (ErrorApiException ex)
        {
            Error(ex.Errores.Count > 0 ? string.Join("\n", ex.Errores.Values.SelectMany(v => v)) : ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Error("No se pudo conectar con el servidor: " + ex.Message);
        }
        finally
        {
            _guardando = false;
            BotonGuardar.IsEnabled = true;
        }
    }

    private void Error(string mensaje)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoError.Text = mensaje;
        CajaValor.Focus();
        CajaValor.SelectAll();
    }
}
