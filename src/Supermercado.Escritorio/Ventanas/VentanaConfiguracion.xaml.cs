using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Escritorio.Impresion;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Configuración (F10, solo administrador): datos del negocio para el tiquete (iguales para todas las
/// cajas, se guardan en el servidor) e impresora de esta caja (se guarda en este PC).
/// </summary>
public partial class VentanaConfiguracion : Window
{
    private const string SinImpresora = "(Esta caja no imprime)";

    private readonly ClienteApi _api;
    private readonly ServicioImpresion _impresion;
    private DatosNegocioDto? _negocioCargado;

    public VentanaConfiguracion(ClienteApi api, ServicioImpresion impresion)
    {
        InitializeComponent();
        _api = api;
        _impresion = impresion;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        MostrarImpresora(_impresion.Configuracion);
        CajaNombre.Focus();

        try
        {
            _negocioCargado = await _api.ObtenerNegocioAsync();
            MostrarNegocio(_negocioCargado);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron traer los datos del negocio: " + ex.Message +
                         " Puede configurar la impresora igual.");
        }
    }

    // ───────────────────────────── Datos del negocio ─────────────────────────────

    private void MostrarNegocio(DatosNegocioDto d)
    {
        CajaNombre.Text = d.Nombre;
        CajaRazonSocial.Text = d.RazonSocial ?? "";
        CajaNit.Text = d.Nit ?? "";
        CajaDireccion.Text = d.Direccion ?? "";
        CajaCiudad.Text = d.Ciudad ?? "";
        CajaTelefono.Text = d.Telefono ?? "";
        CajaEncabezado.Text = d.Encabezado ?? "";
        CajaMensajePie.Text = d.MensajePie ?? "";
    }

    private DatosNegocioDto NegocioDelFormulario() => new DatosNegocioDto(
        CajaNombre.Text, CajaRazonSocial.Text, CajaNit.Text, CajaDireccion.Text, CajaCiudad.Text,
        CajaTelefono.Text, CajaEncabezado.Text, CajaMensajePie.Text).Limpio();

    // ───────────────────────────── Impresora ─────────────────────────────

    private void MostrarImpresora(ConfiguracionImpresora c)
    {
        LlenarImpresoras(c.NombreImpresora);

        if (c.Columnas == DisenoTiquete.ColumnasPapel80)
            OpcionPapel80.IsChecked = true;
        else if (c.Columnas == DisenoTiquete.ColumnasPapel58)
            OpcionPapel58.IsChecked = true;
        else
            OpcionPapelOtro.IsChecked = true;
        CajaColumnas.Text = c.Columnas.ToString();

        ListaCuando.SelectedIndex = (int)c.ImprimirTiquete;
        CasillaCortar.IsChecked = c.CortarPapel;
        CasillaCajon.IsChecked = c.AbrirCajon;
        CasillaTildes.IsChecked = c.QuitarTildes;
        CajaLineasFinales.Text = c.LineasFinales.ToString();
    }

    private void LlenarImpresoras(string? seleccionada)
    {
        var nombres = new List<string> { SinImpresora };
        nombres.AddRange(ImpresoraRaw.Instaladas());
        // Si la guardada ya no aparece (apagada, desinstalada), se deja en la lista para no perderla.
        if (!string.IsNullOrWhiteSpace(seleccionada) && !nombres.Contains(seleccionada))
            nombres.Add(seleccionada);

        ListaImpresoras.ItemsSource = nombres;
        ListaImpresoras.SelectedItem = string.IsNullOrWhiteSpace(seleccionada) ? SinImpresora : seleccionada;
    }

    private void Recargar_Click(object sender, RoutedEventArgs e)
    {
        LlenarImpresoras(ListaImpresoras.SelectedItem as string is { } s && s != SinImpresora ? s : null);
        MostrarInfo("Lista de impresoras actualizada.");
    }

    private void Papel_Checked(object sender, RoutedEventArgs e)
    {
        if (CajaColumnas is null)
            return; // todavía se está construyendo la ventana

        CajaColumnas.IsEnabled = OpcionPapelOtro.IsChecked == true;
        if (OpcionPapel80.IsChecked == true)
            CajaColumnas.Text = DisenoTiquete.ColumnasPapel80.ToString();
        else if (OpcionPapel58.IsChecked == true)
            CajaColumnas.Text = DisenoTiquete.ColumnasPapel58.ToString();
        else
        {
            CajaColumnas.Focus();
            CajaColumnas.SelectAll();
        }
    }

    /// <summary>Lee la configuración del formulario. Devuelve null (y muestra el error) si algo está mal.</summary>
    private ConfiguracionImpresora? ImpresoraDelFormulario()
    {
        if (!int.TryParse(CajaColumnas.Text.Trim(), out var columnas)
            || columnas < DisenoTiquete.MinimoColumnas || columnas > DisenoTiquete.MaximoColumnas)
        {
            Pestanas.SelectedIndex = 1;
            MostrarError($"Las letras por línea deben estar entre {DisenoTiquete.MinimoColumnas} y {DisenoTiquete.MaximoColumnas}.");
            CajaColumnas.Focus();
            return null;
        }

        if (!int.TryParse(CajaLineasFinales.Text.Trim(), out var lineasFinales) || lineasFinales is < 0 or > 20)
        {
            Pestanas.SelectedIndex = 1;
            MostrarError("Los renglones en blanco al final deben estar entre 0 y 20.");
            CajaLineasFinales.Focus();
            return null;
        }

        var nombre = ListaImpresoras.SelectedItem as string;
        return new ConfiguracionImpresora
        {
            NombreImpresora = nombre == SinImpresora ? null : nombre,
            Columnas = columnas,
            CortarPapel = CasillaCortar.IsChecked == true,
            AbrirCajon = CasillaCajon.IsChecked == true,
            QuitarTildes = CasillaTildes.IsChecked == true,
            ImprimirTiquete = ListaCuando.SelectedIndex < 0 ? CuandoImprimir.Siempre : (CuandoImprimir)ListaCuando.SelectedIndex,
            LineasFinales = lineasFinales,
        };
    }

    private async void Prueba_Click(object sender, RoutedEventArgs e)
    {
        if (ImpresoraDelFormulario() is not { } config)
            return;
        if (!config.HayImpresora)
        {
            MostrarError("Escoja una impresora de la lista.");
            return;
        }

        try
        {
            MostrarInfo("Imprimiendo prueba...");
            await _impresion.ImprimirPruebaAsync(config, NegocioDelFormulario());
            MostrarInfo("Prueba enviada. Revise que el texto ocupe todo el ancho y que las tildes salgan bien.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo imprimir: " + ex.Message);
        }
    }

    private async void Cajon_Click(object sender, RoutedEventArgs e)
    {
        if (ImpresoraDelFormulario() is not { } config)
            return;
        if (!config.HayImpresora)
        {
            MostrarError("Escoja la impresora a la que está conectado el cajón.");
            return;
        }

        try
        {
            await _impresion.AbrirCajonAsync(config);
            MostrarInfo("Se envió la orden de abrir el cajón.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MostrarError("No se pudo abrir el cajón: " + ex.Message);
        }
    }

    // ───────────────────────────── Guardar ─────────────────────────────

    private async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (ImpresoraDelFormulario() is not { } impresora)
            return;

        // Los datos del negocio solo se envían si cambiaron (así se puede configurar solo la impresora).
        var negocio = NegocioDelFormulario();
        if (negocio != (_negocioCargado?.Limpio() ?? DatosNegocioDto.Vacio))
        {
            var errores = negocio.Validar();
            if (errores.Count > 0)
            {
                Pestanas.SelectedIndex = 0;
                MostrarError(string.Join("\n", errores.Values.SelectMany(v => v)));
                CajaNombre.Focus();
                return;
            }

            try
            {
                IsEnabled = false;
                _negocioCargado = await _api.GuardarNegocioAsync(negocio);
                _impresion.OlvidarNegocio();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
            {
                Pestanas.SelectedIndex = 0;
                MostrarError("No se pudieron guardar los datos del negocio: " + ex.Message);
                return;
            }
            finally
            {
                IsEnabled = true;
            }
        }

        try
        {
            impresora.Guardar();
            _impresion.Recargar();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Pestanas.SelectedIndex = 1;
            MostrarError($"No se pudo guardar la configuración de la impresora en {ConfiguracionImpresora.Ruta}: {ex.Message}");
            return;
        }

        DialogResult = true;
    }

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = Brushes.Black;
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        TextoEstado.Foreground = Brushes.Firebrick;
        TextoEstado.Text = mensaje;
    }
}
