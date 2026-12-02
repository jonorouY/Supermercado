using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Administración de productos desde la caja (tecla F8): buscar, crear, modificar y desactivar.
/// Los productos no se borran: se desactivan, para no perder el historial de ventas.
/// </summary>
public partial class VentanaGestionProductos : Window
{
    /// <summary>Cada cuánto se vuelve a pedir la lista, para ver los cambios hechos desde otras cajas.</summary>
    private static readonly TimeSpan IntervaloActualizacion = TimeSpan.FromSeconds(5);

    private readonly ClienteApi _api;
    private readonly string? _codigoNuevo;
    private readonly DispatcherTimer _temporizador;
    private string? _ultimaBusqueda;
    private bool _ocupado;
    private bool _cargando;
    private bool _sinConexion;

    /// <param name="codigoNuevo">
    /// Si viene un código (uno que no existía al pasarlo por la caja), se abre de una vez el formulario
    /// para crear ese producto.
    /// </param>
    /// <param name="soloStockBajo">Abrir mostrando solo los productos por pedir (desde la alerta de stock bajo).</param>
    public VentanaGestionProductos(ClienteApi api, string? codigoNuevo = null, bool soloStockBajo = false)
    {
        InitializeComponent();
        _api = api;
        _codigoNuevo = string.IsNullOrWhiteSpace(codigoNuevo) ? null : codigoNuevo.Trim();
        CasillaStockBajo.IsChecked = soloStockBajo;

        _temporizador = new DispatcherTimer { Interval = IntervaloActualizacion };
        _temporizador.Tick += async (_, _) => await ActualizarEnSilencioAsync();
        Activated += async (_, _) => await ActualizarEnSilencioAsync();
        Closed += (_, _) => _temporizador.Stop();
    }

    /// <summary>True si se creó, modificó o desactivó algún producto (la caja actualiza sus precios).</summary>
    public bool HuboCambios { get; private set; }

    /// <summary>El producto que se creó con el código que venía de la caja (para agregarlo a la venta).</summary>
    public ProductoDto? CreadoDesdeCaja { get; private set; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBusqueda.Focus();
        await CargarCategoriasAsync();
        await BuscarAsync();
        _temporizador.Start();

        if (_codigoNuevo is not null)
        {
            var creado = await AbrirFormularioAsync(null, _codigoNuevo);
            if (creado is not null && creado.CodigoBarras == _codigoNuevo)
            {
                CreadoDesdeCaja = creado;
                Close(); // vuelve a la caja, que agrega el producto a la venta
            }
        }
    }

    // ───────────────────────────── Teclado ─────────────────────────────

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
                return;

            // Enter en la búsqueda: busca. Si el texto no cambió desde la última búsqueda, modifica el seleccionado.
            case Key.Enter when CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text != _ultimaBusqueda:
                e.Handled = true;
                await BuscarAsync();
                break;

            case Key.Enter:
                e.Handled = true;
                await ModificarAsync();
                break;

            case Key.F2:
                e.Handled = true;
                await AbrirFormularioAsync(null, null);
                break;

            case Key.F3:
                e.Handled = true;
                await AbrirInventarioAsync();
                break;

            // Supr: si se está escribiendo en la búsqueda, borra letras normalmente.
            case Key.Delete when !(CajaBusqueda.IsKeyboardFocusWithin && CajaBusqueda.Text.Length > 0):
                e.Handled = true;
                await CambiarActivoAsync();
                break;

            case Key.F5:
                e.Handled = true;
                CasillaInactivos.IsChecked = CasillaInactivos.IsChecked != true;
                await BuscarAsync();
                break;

            case Key.F6:
                e.Handled = true;
                CasillaStockBajo.IsChecked = CasillaStockBajo.IsChecked != true;
                await BuscarAsync();
                break;

            case Key.F7:
                e.Handled = true;
                await ImportarAsync();
                break;

            case Key.F8:
                e.Handled = true;
                await AbrirCategoriasAsync();
                break;

            case Key.F9:
                e.Handled = true;
                new VentanaProveedores(_api) { Owner = this }.ShowDialog();
                break;

            // Desde la búsqueda, las flechas mueven la selección de la tabla.
            case Key.Down or Key.Up when CajaBusqueda.IsKeyboardFocusWithin && TablaProductos.Items.Count > 0:
                e.Handled = true;
                var nuevo = TablaProductos.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                TablaProductos.SelectedIndex = Math.Clamp(nuevo, 0, TablaProductos.Items.Count - 1);
                TablaProductos.ScrollIntoView(TablaProductos.SelectedItem);
                return;

            default:
                return;
        }

        CajaBusqueda.Focus();
    }

    private async void Nuevo_Click(object sender, RoutedEventArgs e) => await AbrirFormularioAsync(null, null);

    private async void Modificar_Click(object sender, RoutedEventArgs e) => await ModificarAsync();

    private async void Activar_Click(object sender, RoutedEventArgs e) => await CambiarActivoAsync();

    private async void Inventario_Click(object sender, RoutedEventArgs e) => await AbrirInventarioAsync();

    private async void Importar_Click(object sender, RoutedEventArgs e) => await ImportarAsync();

    /// <summary>F7: importar productos desde Excel (crea los nuevos y actualiza precios de los que existen).</summary>
    private async Task ImportarAsync()
    {
        var ventana = new VentanaImportarProductos(_api) { Owner = this };
        ventana.ShowDialog();
        if (ventana.HuboCambios)
        {
            HuboCambios = true;
            await BuscarAsync();
            MostrarInfo("Productos importados. La lista está al día.");
        }
        CajaBusqueda.Focus();
    }

    private async void CasillaInactivos_Click(object sender, RoutedEventArgs e) => await BuscarAsync();

    private async void Categorias_Click(object sender, RoutedEventArgs e) => await AbrirCategoriasAsync();

    private void Proveedores_Click(object sender, RoutedEventArgs e)
    {
        new VentanaProveedores(_api) { Owner = this }.ShowDialog();
        CajaBusqueda.Focus();
    }

    // ───────────────────────────── Categorías ─────────────────────────────

    /// <summary>Una opción del filtro: Id null = todas; 0 = sin categoría.</summary>
    private sealed record OpcionCategoria(int? Id, string Texto);

    private bool _cargandoCategorias;

    /// <summary>La categoría escogida en el filtro (null = todas; 0 = sin categoría).</summary>
    private int? CategoriaFiltrada => (ListaFiltroCategoria.SelectedItem as OpcionCategoria)?.Id;

    /// <summary>Llena el filtro de categorías, conservando la que estaba escogida si todavía existe.</summary>
    private async Task CargarCategoriasAsync()
    {
        IReadOnlyList<CategoriaDto> categorias;
        try
        {
            categorias = await _api.ListarCategoriasAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            categorias = [];
        }

        var anterior = CategoriaFiltrada;
        var opciones = new List<OpcionCategoria> { new(null, "Todas"), new(0, "Sin categoría") };
        opciones.AddRange(categorias.Select(c => new OpcionCategoria(c.Id, $"{c.Nombre} ({c.CantidadProductos})")));

        _cargandoCategorias = true;
        try
        {
            ListaFiltroCategoria.ItemsSource = opciones;
            ListaFiltroCategoria.SelectedItem = opciones.FirstOrDefault(o => o.Id == anterior) ?? opciones[0];
        }
        finally
        {
            _cargandoCategorias = false;
        }
    }

    private async void FiltroCategoria_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cargandoCategorias || !IsLoaded)
            return;
        await BuscarAsync();
        CajaBusqueda.Focus();
    }

    /// <summary>F8: crear, renombrar y eliminar categorías.</summary>
    private async Task AbrirCategoriasAsync()
    {
        var ventana = new VentanaCategorias(_api) { Owner = this };
        ventana.ShowDialog();
        if (ventana.HuboCambios)
        {
            await CargarCategoriasAsync();
            await BuscarAsync();
        }
        CajaBusqueda.Focus();
    }

    private async void TablaProductos_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await ModificarAsync();

    private void TablaProductos_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        BotonActivar.Content = Seleccionado?.Activo == false ? "Activar (Supr)" : "Desactivar (Supr)";

    // ───────────────────────────── Acciones ─────────────────────────────

    private ProductoDto? Seleccionado => (TablaProductos.SelectedItem as FilaProducto)?.Producto;

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        _ultimaBusqueda = CajaBusqueda.Text;
        seleccionarId ??= Seleccionado?.Id;
        MostrarInfo("Buscando...");
        _cargando = true;
        try
        {
            var soloBajos = CasillaStockBajo.IsChecked == true;
            var productos = await _api.ListarProductosAsync(CajaBusqueda.Text, CasillaInactivos.IsChecked == true, soloBajos,
                CategoriaFiltrada);
            MostrarProductos(productos, seleccionarId);
            _sinConexion = false;

            MostrarInfo(productos.Count switch
            {
                0 when soloBajos => "Ningún producto está en stock bajo. (Solo salen los que tienen un mínimo y llegaron a él.)",
                _ when soloBajos => $"{productos.Count} productos por pedir (llegaron a su mínimo). Presione F3 para registrar lo que llegue.",
                0 => "No se encontraron productos. Presione F2 para crear uno nuevo.",
                ClienteApi.MaximoProductosPorBusqueda =>
                    $"Se muestran los primeros {productos.Count} productos. Escriba parte del nombre o código para encontrar otros.",
                1 => "1 producto",
                _ => $"{productos.Count} productos",
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar la lista: " + ex.Message);
        }
        finally
        {
            _cargando = false;
        }
    }

    /// <summary>
    /// Vuelve a pedir la lista con la última búsqueda hecha, para ver lo que cambiaron otras cajas.
    /// No suena ni cambia el mensaje de abajo (salvo si se pierde o se recupera la conexión), y conserva
    /// el producto seleccionado. No hace nada mientras se busca, se guarda o hay un formulario abierto.
    /// </summary>
    private async Task ActualizarEnSilencioAsync()
    {
        if (_cargando || _ocupado || !IsLoaded || OwnedWindows.Count > 0)
            return;

        _cargando = true;
        try
        {
            var productos = await _api.ListarProductosAsync(_ultimaBusqueda, CasillaInactivos.IsChecked == true,
                CasillaStockBajo.IsChecked == true, CategoriaFiltrada);
            var actuales = (TablaProductos.ItemsSource as IEnumerable<FilaProducto>)?.Select(f => f.Producto);
            if (actuales is null || !actuales.SequenceEqual(productos))
                MostrarProductos(productos, Seleccionado?.Id);

            if (_sinConexion)
            {
                _sinConexion = false;
                MostrarInfo("Se recuperó la conexión con el servidor.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_sinConexion)
            {
                _sinConexion = true;
                MostrarError("Se perdió la conexión con el servidor. La lista puede no estar al día; se reintentará sola.");
            }
        }
        finally
        {
            _cargando = false;
        }
    }

    /// <summary>Pone los productos en la tabla y deja seleccionado el indicado (o el primero).</summary>
    private void MostrarProductos(IReadOnlyCollection<ProductoDto> productos, int? seleccionarId)
    {
        var filas = productos.Select(p => new FilaProducto(p)).ToList();
        TablaProductos.ItemsSource = filas;

        var fila = filas.FirstOrDefault(f => f.Producto.Id == seleccionarId) ?? filas.FirstOrDefault();
        if (fila is not null)
        {
            TablaProductos.SelectedItem = fila;
            TablaProductos.ScrollIntoView(fila);
        }
    }

    private async Task ModificarAsync()
    {
        if (Seleccionado is not { } producto)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger uno.");
            return;
        }

        // Se trae otra vez del servidor por si otra caja lo cambió hace poco.
        ProductoDto? actual;
        try
        {
            actual = await _api.ObtenerProductoAsync(producto.Id);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo consultar el producto: " + ex.Message);
            return;
        }

        if (actual is null)
        {
            MostrarError("Ese producto ya no existe en el servidor. Se actualizó la lista.");
            await BuscarAsync();
            return;
        }

        await AbrirFormularioAsync(actual, null);
    }

    /// <summary>Abre el formulario. Devuelve el producto guardado, o null si se canceló.</summary>
    private async Task<ProductoDto?> AbrirFormularioAsync(ProductoDto? existente, string? codigoInicial)
    {
        var ventana = new VentanaEditarProducto(_api, existente, codigoInicial) { Owner = this };
        if (ventana.ShowDialog() != true || ventana.Guardado is not { } guardado)
        {
            CajaBusqueda.Focus();
            return null;
        }

        HuboCambios = true;

        // Un producto nuevo se busca por su código, para que aparezca en la lista.
        if (existente is null)
            CajaBusqueda.Text = guardado.CodigoBarras;
        if (!guardado.Activo)
            CasillaInactivos.IsChecked = true;

        // Pudo crearse una categoría nueva; y si el filtro es de otra categoría, el producto no se vería.
        await CargarCategoriasAsync();
        if (CategoriaFiltrada is { } filtro && filtro != (guardado.CategoriaId ?? 0))
        {
            // Sin disparar otra búsqueda: la de abajo ya trae la lista.
            _cargandoCategorias = true;
            ListaFiltroCategoria.SelectedIndex = 0; // Todas
            _cargandoCategorias = false;
        }

        await BuscarAsync(guardado.Id);
        MostrarInfo(existente is null ? $"Se creó «{guardado.Nombre}»." : $"Se guardaron los cambios de «{guardado.Nombre}».");
        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
        return guardado;
    }

    /// <summary>Abre el inventario del producto seleccionado: llegada de mercancía, conteo, pérdidas e historial.</summary>
    private async Task AbrirInventarioAsync()
    {
        if (Seleccionado is not { } producto)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger uno.");
            return;
        }

        var ventana = new VentanaInventario(_api, producto) { Owner = this };
        ventana.ShowDialog();

        if (ventana.HuboCambios)
        {
            HuboCambios = true;
            await BuscarAsync(producto.Id);
            MostrarInfo($"Se actualizó el inventario de «{producto.Nombre}».");
        }
        CajaBusqueda.Focus();
    }

    /// <summary>Desactiva el producto seleccionado, o lo vuelve a activar si ya estaba desactivado.</summary>
    private async Task CambiarActivoAsync()
    {
        if (Seleccionado is not { } producto)
        {
            MostrarError("No hay ningún producto seleccionado. Use las flechas ↑ ↓ para escoger uno.");
            return;
        }

        var pregunta = producto.Activo
            ? $"¿Desactivar «{producto.Nombre}»?\n\nYa no se podrá vender ni aparecerá en las búsquedas. " +
              "No se borra: sus ventas anteriores se conservan y se puede volver a activar (F5 para verlo)."
            : $"¿Volver a activar «{producto.Nombre}»?\n\nSe podrá vender otra vez.";
        if (MessageBox.Show(this, pregunta, producto.Activo ? "Desactivar producto" : "Activar producto",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        try
        {
            if (producto.Activo)
            {
                await _api.DesactivarProductoAsync(producto.Id);
            }
            else
            {
                // Se activa con los datos que tiene ahora el servidor (no con los de la lista, que pueden ser viejos).
                var actual = await _api.ObtenerProductoAsync(producto.Id) ?? producto;
                await _api.ActualizarProductoAsync(producto.Id, new GuardarProductoDto(
                    actual.CodigoBarras, actual.Nombre, actual.PrecioVenta, actual.Costo,
                    actual.PorcentajeIva, actual.Stock, Activo: true, Version: actual.Version));
            }

            HuboCambios = true;
            var mensaje = producto.Activo ? $"Se desactivó «{producto.Nombre}»." : $"Se activó «{producto.Nombre}».";
            await BuscarAsync(producto.Id);
            MostrarInfo(mensaje);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cambiar el producto: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
            CajaBusqueda.Focus();
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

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

    /// <summary>Una fila de la tabla: el producto más el texto de su estado.</summary>
    public sealed record FilaProducto(ProductoDto Producto)
    {
        public string CodigoBarras => Producto.CodigoBarras;
        public string Nombre => Producto.Nombre;
        public string Categoria => Producto.Categoria ?? "";
        public decimal PrecioVenta => Producto.PrecioVenta;
        public decimal Costo => Producto.Costo;
        public decimal PorcentajeIva => Producto.PorcentajeIva;
        public decimal Stock => Producto.Stock;
        public string Minimo => Producto.StockMinimo > 0 ? Producto.StockMinimo.ToString("0.###") : "";
        public bool StockBajo => Producto.Activo && Producto.StockBajo;
        public bool Activo => Producto.Activo;
        public string Estado => !Producto.Activo ? "Desactivado" : Producto.StockBajo ? "Pedir" : "Activo";
    }
}
