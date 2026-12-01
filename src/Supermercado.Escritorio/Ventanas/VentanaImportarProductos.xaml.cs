using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Importar productos desde Excel (F7 en Administrar productos). Primero muestra qué va a pasar con cada
/// fila (crear, actualizar, sin cambios o error) y solo guarda cuando se confirma.
/// </summary>
public partial class VentanaImportarProductos : Window
{
    private readonly ClienteApi _api;
    private List<FilaImportacionDto> _filas = [];
    private ResultadoImportacionDto? _revision;
    private bool _ocupado;

    public VentanaImportarProductos(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
        MostrarInfo("Escoja un archivo de Excel (.xlsx) o .csv. Si no tiene uno, descargue la plantilla y llénela.");
    }

    /// <summary>True si se crearon o actualizaron productos.</summary>
    public bool HuboCambios { get; private set; }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.F2:
                e.Handled = true;
                await EscogerAsync();
                break;
            case Key.Enter when BotonImportar.IsEnabled:
                e.Handled = true;
                await ImportarAsync();
                break;
        }
    }

    private async void Escoger_Click(object sender, RoutedEventArgs e) => await EscogerAsync();

    private async void Importar_Click(object sender, RoutedEventArgs e) => await ImportarAsync();

    private void Plantilla_Click(object sender, RoutedEventArgs e)
    {
        var dialogo = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Guardar plantilla de productos",
            FileName = "Plantilla productos.xlsx",
            Filter = "Excel (*.xlsx)|*.xlsx",
        };
        if (dialogo.ShowDialog(this) != true)
            return;
        try
        {
            LectorPlanilla.CrearPlantilla(dialogo.FileName);
            MostrarInfo("Plantilla guardada. Llénela en Excel, guárdela y luego escójala aquí (F2).");
            if (MessageBox.Show(this, "¿Abrir la plantilla en Excel ahora?", "Plantilla", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialogo.FileName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MostrarError("No se pudo guardar la plantilla: " + ex.Message);
        }
    }

    // ───────────────────────────── Revisar ─────────────────────────────

    private async Task EscogerAsync()
    {
        var dialogo = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escoger archivo de productos",
            Filter = "Excel o CSV (*.xlsx;*.csv)|*.xlsx;*.xlsm;*.csv;*.txt|Todos los archivos (*.*)|*.*",
        };
        if (dialogo.ShowDialog(this) != true)
            return;

        _ocupado = true;
        BotonImportar.IsEnabled = false;
        TablaFilas.ItemsSource = null;
        TextoResumen.Text = "";
        TextoArchivo.Text = "Archivo: " + dialogo.FileName;
        MostrarInfo("Leyendo el archivo...");
        try
        {
            var planilla = await Task.Run(() => LectorPlanilla.Leer(dialogo.FileName));
            var (filas, problemas) = PlanillaProductos.Interpretar(planilla.Encabezados, planilla.Filas, planilla.PrimeraFila);
            if (problemas.Count > 0)
            {
                MostrarError(string.Join(" ", problemas) + " Columnas que se entienden: " +
                             string.Join(", ", PlanillaProductos.EncabezadosPlantilla) + ".");
                return;
            }
            if (filas.Count == 0)
            {
                MostrarError("El archivo no tiene productos (solo títulos o filas vacías).");
                return;
            }
            if (filas.Count > ImportarProductosDto.MaximoFilas)
            {
                MostrarError($"El archivo tiene {filas.Count:N0} productos; se pueden importar máximo {ImportarProductosDto.MaximoFilas:N0} a la vez. Divídalo en partes.");
                return;
            }

            MostrarInfo($"Revisando {filas.Count:N0} productos con el servidor...");
            _filas = filas;
            _revision = await _api.ImportarProductosAsync(new ImportarProductosDto(filas, SoloRevisar: true));
            MostrarResultado(_revision);

            var aplicables = _revision.Crear + _revision.Actualizar;
            BotonImportar.IsEnabled = aplicables > 0;
            BotonImportar.Content = $"Importar ({aplicables:N0}) (Enter)";
            if (aplicables > 0)
                MostrarInfo("Revise la lista. Si todo está bien, presione Importar (Enter)." +
                            (_revision.Errores > 0 ? " Las filas en rojo NO se importan: corríjalas en el Excel si las necesita." : ""));
            else
                MostrarInfo("No hay nada que importar: todo está al día o tiene errores.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MostrarError("No se pudo leer el archivo: " + ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo revisar con el servidor: " + ex.Message);
        }
        catch (Exception ex) when (ex.GetType().Namespace?.StartsWith("ClosedXML", StringComparison.Ordinal) == true
                                   || ex is System.Xml.XmlException)
        {
            MostrarError("El archivo no parece un Excel válido (¿está dañado?): " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    // ───────────────────────────── Importar ─────────────────────────────

    private async Task ImportarAsync()
    {
        if (_revision is not { } r || r.Crear + r.Actualizar == 0)
            return;

        var pregunta = $"Se van a crear {r.Crear:N0} productos y actualizar {r.Actualizar:N0}." +
                       (r.Errores > 0 ? $"\n{r.Errores:N0} filas con error NO se importan." : "") +
                       "\n\n¿Continuar?";
        if (MessageBox.Show(this, pregunta, "Importar productos", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        BotonImportar.IsEnabled = false;
        MostrarInfo("Importando...");
        try
        {
            var resultado = await _api.ImportarProductosAsync(new ImportarProductosDto(_filas, SoloRevisar: false));
            HuboCambios = resultado.Crear + resultado.Actualizar > 0;
            MostrarResultado(resultado);
            _revision = null;
            MostrarInfo($"Listo: se crearon {resultado.Crear:N0} productos y se actualizaron {resultado.Actualizar:N0}.");
            MessageBox.Show(this, $"Importación terminada.\n\nCreados: {resultado.Crear:N0}\nActualizados: {resultado.Actualizar:N0}" +
                                  (resultado.Errores > 0 ? $"\nCon error (no importados): {resultado.Errores:N0}" : ""),
                "Importar productos", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo importar (no se guardó nada): " + ex.Message);
            BotonImportar.IsEnabled = true;
        }
        finally
        {
            _ocupado = false;
        }
    }

    private void MostrarResultado(ResultadoImportacionDto r)
    {
        TablaFilas.ItemsSource = r.Filas
            .OrderBy(f => f.Accion switch
            {
                AccionImportacion.Error => 0,
                AccionImportacion.Crear => 1,
                AccionImportacion.Actualizar => 2,
                _ => 3,
            })
            .ThenBy(f => f.NumeroFila)
            .Select(f => new
            {
                f.NumeroFila,
                f.Accion,
                Que = f.Accion switch
                {
                    AccionImportacion.Crear => r.Guardado ? "Creado" : "Crear",
                    AccionImportacion.Actualizar => r.Guardado ? "Actualizado" : "Actualizar",
                    AccionImportacion.SinCambios => "Sin cambios",
                    _ => "Error",
                },
                f.CodigoBarras,
                f.Nombre,
                f.Detalle,
            })
            .ToList();

        TextoResumen.Text = $"Nuevos: {r.Crear:N0}   ·   Se actualizan: {r.Actualizar:N0}   ·   Sin cambios: {r.SinCambios:N0}   ·   Con error: {r.Errores:N0}";
        TextoResumen.Foreground = r.Errores > 0 ? Brushes.Firebrick : Brushes.Black;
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
