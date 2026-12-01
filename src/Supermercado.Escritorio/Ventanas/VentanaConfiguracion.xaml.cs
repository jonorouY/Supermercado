using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Respaldos;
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

        await CargarRespaldosAsync();
    }

    // ───────────────────────────── Copias de seguridad ─────────────────────────────

    private static readonly System.Globalization.CultureInfo Colombia = System.Globalization.CultureInfo.GetCultureInfo("es-CO");

    private async Task CargarRespaldosAsync()
    {
        try
        {
            var estado = await _api.EstadoRespaldosAsync();
            MostrarRespaldos(estado);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            TextoRespaldos.Text = "No se pudo consultar el estado de las copias: " + ex.Message;
            TextoRespaldos.Foreground = Brushes.Firebrick;
        }
    }

    private void MostrarRespaldos(EstadoRespaldosDto estado)
    {
        {
            CajaCarpetaCopias.Text = estado.Carpeta;
            CajaCarpetaExtra.Text = estado.CarpetaExtra ?? "";
            CajaHoraCopia.Text = estado.HoraDiaria;
            CajaConservar.Text = estado.Conservar.ToString();

            TablaCopias.ItemsSource = estado.Copias.Select(c => new
            {
                Fecha = c.FechaHora.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia),
                Tamano = Tamano(c.TamanoBytes),
                c.Nombre,
            }).ToList();

            var lineas = new List<string>();
            if (estado.PgDump is null)
                lineas.Add("⚠ No se encontró pg_dump.exe en el servidor: no se pueden sacar copias. Revise que PostgreSQL esté instalado.");
            lineas.Add(estado.Automatico
                ? $"Copia automática todos los días a las {estado.HoraDiaria}. Se guardan las últimas {estado.Conservar}."
                : "Las copias automáticas están apagadas: solo se sacan con el botón.");
            lineas.Add($"Carpeta: {estado.Carpeta}" + (estado.CarpetaExtra is null ? "" : $"   ·   También en: {estado.CarpetaExtra}"));
            if (estado.Copias.FirstOrDefault() is { } ultima)
                lineas.Add($"Última copia: {ultima.FechaHora.ToLocalTime().ToString("dd/MM/yyyy h:mm tt", Colombia)}.");
            else
                lineas.Add("⚠ Todavía no hay ninguna copia.");
            if (estado.Ultimo is { Exito: false } fallo)
                lineas.Add("⚠ La última vez falló: " + fallo.Mensaje);
            else if (estado.Ultimo?.Aviso is { } aviso)
                lineas.Add("⚠ " + aviso);

            TextoRespaldos.Text = string.Join("\n", lineas);
            TextoRespaldos.Foreground = lineas.Any(l => l.StartsWith('⚠')) ? Brushes.Firebrick : Brushes.Black;
        }
    }

    private async void GuardarRespaldos_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(CajaConservar.Text.Trim(), out var conservar))
        {
            MostrarError("Escriba cuántas copias guardar (un número, por ejemplo 30).");
            CajaConservar.Focus();
            return;
        }

        var datos = new ConfiguracionRespaldosDto(CajaCarpetaCopias.Text, CajaCarpetaExtra.Text, CajaHoraCopia.Text, conservar);
        var errores = datos.Validar();
        if (errores.Count > 0)
        {
            MostrarError(string.Join("\n", errores.Values.SelectMany(v => v)));
            return;
        }

        try
        {
            MostrarRespaldos(await _api.GuardarConfiguracionRespaldosAsync(datos));
            MostrarInfo("Configuración de copias guardada.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo guardar la configuración de copias: " + ex.Message);
        }
    }

    private void ExaminarCarpeta_Click(object sender, RoutedEventArgs e) => Examinar(CajaCarpetaCopias, "Carpeta de las copias de seguridad");

    private void ExaminarExtra_Click(object sender, RoutedEventArgs e) =>
        Examinar(CajaCarpetaExtra, "Carpeta extra (USB, OneDrive, Google Drive)");

    private void QuitarExtra_Click(object sender, RoutedEventArgs e) => CajaCarpetaExtra.Clear();

    private void Examinar(System.Windows.Controls.TextBox caja, string titulo)
    {
        var dialogo = new Microsoft.Win32.OpenFolderDialog { Title = titulo };
        if (Directory.Exists(caja.Text.Trim()))
            dialogo.InitialDirectory = caja.Text.Trim();
        if (dialogo.ShowDialog(this) == true)
            caja.Text = dialogo.FolderName;
    }

    /// <summary>Abre la carpeta en el explorador (solo si esta caja es el PC del servidor, o la carpeta es compartida).</summary>
    private void AbrirCarpeta_Click(object sender, RoutedEventArgs e)
    {
        var carpeta = CajaCarpetaCopias.Text.Trim();
        if (!Directory.Exists(carpeta))
        {
            MostrarError($"La carpeta {carpeta} no está en este computador. Las copias están en el PC del servidor.");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{carpeta}\"") { UseShellExecute = true });
    }

    private async void ActualizarRespaldos_Click(object sender, RoutedEventArgs e) => await CargarRespaldosAsync();

    private async void Respaldo_Click(object sender, RoutedEventArgs e)
    {
        BotonRespaldo.IsEnabled = false;
        MostrarInfo("Sacando la copia de seguridad... (puede tardar un poco)");
        try
        {
            var resultado = await _api.HacerRespaldoAsync();
            if (resultado.Exito)
                MostrarInfo($"Copia guardada: {resultado.Archivo} ({Tamano(resultado.TamanoBytes)})." +
                            (resultado.Aviso is null ? "" : " Aviso: " + resultado.Aviso));
            else
                MostrarError("No se pudo sacar la copia: " + resultado.Mensaje);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo sacar la copia: " + ex.Message);
        }
        finally
        {
            BotonRespaldo.IsEnabled = true;
        }
        await CargarRespaldosAsync();
    }

    private static string Tamano(long bytes) => bytes switch
    {
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", Colombia) + " KB",
        _ => (bytes / 1024.0 / 1024.0).ToString("0.#", Colombia) + " MB",
    };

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
        CajaDescuentoMaximo.Text = d.DescuentoMaximoCajero.ToString("0.##", Colombia);

        var balanza = d.FormatoBalanza;
        CajaBalanzaPrefijo.Text = balanza.Prefijo;
        CajaBalanzaDigitosCodigo.Text = balanza.DigitosCodigo.ToString(Colombia);
        CajaBalanzaDigitosPeso.Text = balanza.DigitosPeso.ToString(Colombia);
        CajaBalanzaDecimales.Text = balanza.DecimalesPeso.ToString(Colombia);
    }

    private DatosNegocioDto NegocioDelFormulario() => new DatosNegocioDto(
        CajaNombre.Text, CajaRazonSocial.Text, CajaNit.Text, CajaDireccion.Text, CajaCiudad.Text,
        CajaTelefono.Text, CajaEncabezado.Text, CajaMensajePie.Text, LeerDescuentoMaximo(), BalanzaDelFormulario()).Limpio();

    /// <summary>El formato de la balanza escrito (los números no válidos quedan en -1 y Validar los rechaza).</summary>
    private Supermercado.Contratos.Productos.FormatoBalanza BalanzaDelFormulario()
    {
        static int Leer(string texto) => int.TryParse(texto.Trim(), out var n) ? n : -1;
        return new(CajaBalanzaPrefijo.Text.Trim(), Leer(CajaBalanzaDigitosCodigo.Text), Leer(CajaBalanzaDigitosPeso.Text),
            Leer(CajaBalanzaDecimales.Text));
    }

    /// <summary>Muestra cómo se lee una etiqueta con el formato escrito (o qué está mal).</summary>
    private void Balanza_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!IsInitialized || TextoEjemploBalanza is null)
            return;
        var f = BalanzaDelFormulario();
        var errores = f.Validar();
        if (errores.Count > 0)
        {
            TextoEjemploBalanza.Foreground = System.Windows.Media.Brushes.Firebrick;
            TextoEjemploBalanza.Text = string.Join("\n", errores.Values.SelectMany(v => v));
            return;
        }

        // Ejemplo: producto 1, 0,755 kg (o lo que quepa con esos decimales).
        var codigo = "1".PadLeft(f.DigitosCodigo, '0');
        var pesoEjemplo = 0.755m;
        var peso = ((long)(pesoEjemplo * (decimal)Math.Pow(10, f.DecimalesPeso))).ToString().PadLeft(f.DigitosPeso, '0');
        var relleno = new string('0', f.DigitosRelleno);
        TextoEjemploBalanza.Foreground = System.Windows.Media.Brushes.DimGray;
        TextoEjemploBalanza.Text =
            $"Ejemplo de etiqueta:  {f.Prefijo} | {codigo} | {(relleno.Length > 0 ? relleno + " | " : "")}{peso} | control\n" +
            $"                      prefijo  código  {(relleno.Length > 0 ? "relleno  " : "")}peso\n" +
            $"Se lee como: producto con código de balanza 1, {decimal.Parse(peso) / (decimal)Math.Pow(10, f.DecimalesPeso):0.###} kg.";
    }

    /// <summary>Lee el tope de descuento ("10", "12,5" o "10 %"). Si no es un número devuelve -1 (Validar lo rechaza).</summary>
    private decimal LeerDescuentoMaximo()
    {
        var limpio = CajaDescuentoMaximo.Text.Replace("%", "").Trim().Replace('.', ',');
        return decimal.TryParse(limpio, System.Globalization.NumberStyles.AllowDecimalPoint, Colombia, out var valor) ? valor : -1;
    }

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
