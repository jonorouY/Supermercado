using System.Globalization;
using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Supermercado.Contratos;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Caja;
using Supermercado.Escritorio.Servicios;
using Supermercado.Escritorio.Ventanas;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Productos (F8): la lista con búsqueda y filtros a la izquierda y el formulario del escogido a la derecha.
/// Se crean, modifican y desactivan (no se borran, para no perder el historial de ventas). La lista se
/// actualiza sola cada pocos segundos para ver los cambios hechos desde otras cajas.
/// </summary>
public partial class PaginaProductos : UserControl, IPagina
{
    private static readonly CultureInfo Colombia = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>Cada cuánto se vuelve a pedir la lista, para ver los cambios hechos desde otras cajas (los propios se ven al instante).</summary>
    private static readonly TimeSpan IntervaloActualizacion = TimeSpan.FromSeconds(30);

    private readonly ClienteApi _api;
    private readonly DispatcherTimer _temporizador;
    private readonly ConsultasPagina _consultas = new();
    private string? _codigoNuevo;

    private IReadOnlyList<ProductoDto> _productos = [];
    private string? _ultimaBusqueda;
    private bool _verDesactivados;
    private bool _cargando;
    private bool _ocupado;
    private bool _sinConexion;

    // Formulario
    private ProductoDto? _enFormulario; // null = producto nuevo
    private bool _llenando;
    private bool _sucio;
    private bool _cambiandoSeleccion;
    private bool _modoNuevo; // el formulario es de un producto nuevo (la lista no tiene ninguno escogido)

    /// <param name="codigoNuevo">
    /// Un código que se pasó por la caja y no existía: se abre de una vez el formulario para crear ese producto.
    /// </param>
    /// <param name="soloStockBajo">Abrir mostrando solo los productos por pedir.</param>
    public PaginaProductos(ClienteApi api, string? codigoNuevo = null, bool soloStockBajo = false)
    {
        InitializeComponent();
        FormatoMonto.AlEditar(CajaPrecio);
        FormatoMonto.AlEditar(CajaCosto);
        _api = api;
        _codigoNuevo = string.IsNullOrWhiteSpace(codigoNuevo) ? null : codigoNuevo.Trim();
        if (soloStockBajo)
            FiltroStockBajo.IsChecked = true;

        _temporizador = new DispatcherTimer { Interval = IntervaloActualizacion };
        _temporizador.Tick += async (_, _) => await ActualizarEnSilencioAsync();
        Loaded += async (_, _) => await AlCargarAsync();
    }

    /// <summary>True si se creó, modificó o desactivó algún producto (la caja actualiza sus precios).</summary>
    public bool HuboCambios { get; private set; }

    /// <summary>Se creó el producto del código que venía de la caja: la caja lo agrega a la venta.</summary>
    public event Action<ProductoDto>? CreadoDesdeCaja;

    private async Task AlCargarAsync()
    {
        await CargarCategoriasAsync();
        await CargarProveedoresAsync();
        await BuscarAsync();
        if (_consultas.Canceladas)
            return;

        _temporizador.Start();

        if (_codigoNuevo is not null)
            NuevoProducto(_codigoNuevo);
        else
            CajaBusqueda.Focus();
    }

    private async Task CargarProveedoresAsync()
    {
        if (_consultas.Canceladas)
            return;
        try
        {
            var proveedores = await _api.ProveedoresParaProductoAsync(_consultas.Token);
            if (_consultas.Canceladas)
                return;

            ListaProveedores.ItemsSource = new[] { new ProveedorOpcionDto(0, "Sin proveedor") }.Concat(proveedores).ToArray();
            ListaProveedores.IsEnabled = true;
            ListaProveedores.ToolTip = "Los proveedores se crean desde Más opciones → Proveedores.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            ListaProveedores.ToolTip = "La lista de proveedores no está disponible. Vuelva a abrir Productos para reintentar.";
        }
    }

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        var enBusqueda = CajaBusqueda.IsKeyboardFocusWithin;
        var enFormulario = Formulario.IsKeyboardFocusWithin;
        switch (e.Key)
        {
            // Enter en la búsqueda: busca; si el texto no cambió, pasa al formulario del escogido.
            case Key.Enter when enBusqueda && CajaBusqueda.Text != _ultimaBusqueda:
                Lanzar(() => BuscarAsync());
                return true;

            // El lector de código presiona Enter al final: en el código, Enter pasa al nombre.
            case Key.Enter when CajaCodigo.IsKeyboardFocusWithin:
                CajaNombre.Focus();
                CajaNombre.SelectAll();
                return true;

            case Key.Enter when enFormulario:
                Lanzar(GuardarAsync);
                return true;

            case Key.Enter:
                CajaNombre.Focus();
                CajaNombre.SelectAll();
                return true;

            case Key.Escape when MenuMas.IsOpen || MenuCategorias.IsOpen:
                CerrarMenus();
                return true;

            case Key.Escape when _sucio:
                Deshacer();
                return true;

            case Key.F2:
                if (ConfirmarDescartar())
                    NuevoProducto(null);
                return true;

            case Key.F3:
                Lanzar(AbrirInventarioAsync);
                return true;

            case Key.F5:
                Lanzar(CambiarVerDesactivadosAsync);
                return true;

            case Key.F6:
                if (FiltroStockBajo.IsChecked == true)
                    FiltroTodos.IsChecked = true;
                else
                    FiltroStockBajo.IsChecked = true;
                return true;

            case Key.F7:
                Lanzar(ImportarAsync);
                return true;

            case Key.F8:
                Lanzar(AbrirCategoriasAsync);
                return true;

            case Key.F9:
                AbrirProveedores();
                return true;

            // Mayús + Supr: desactivar o activar.
            case Key.Delete when Keyboard.Modifiers == ModifierKeys.Shift && !enFormulario:
                Lanzar(CambiarActivoAsync);
                return true;

            // Supr dentro de una casilla con texto borra letras; fuera de ellas elimina el producto (si nunca se vendió).
            case Key.Delete when !(Keyboard.FocusedElement is TextBox caja && caja.Text.Length > 0) && !enFormulario:
                Lanzar(EliminarAsync);
                return true;

            case Key.Up or Key.Down when !enFormulario && ListaProductos.Items.Count > 0:
                var nuevo = Math.Clamp(ListaProductos.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, ListaProductos.Items.Count - 1);
                ListaProductos.SelectedIndex = nuevo;
                ListaProductos.ScrollIntoView(ListaProductos.SelectedItem);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Hace la tarea larga de una tecla después de marcarla como usada (los errores llegan al aviso general).</summary>
    private static async void Lanzar(Func<Task> tarea) => await tarea();

    public bool PuedeSalir() => !_ocupado && ConfirmarDescartar();

    public void AlSalir()
    {
        _temporizador.Stop();
        _consultas.Cancelar();
    }

    public void Enfocar()
    {
        if (_consultas.Canceladas)
            return;

        CajaBusqueda.Focus();
        CajaBusqueda.SelectAll();
    }

    // ───────────────────────────── Botones ─────────────────────────────

    private void Nuevo_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ConfirmarDescartar())
            NuevoProducto(null);
    }

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

    /// <summary>Opción de la lista de categorías para dejar el producto sin categoría.</summary>
    private const string SinCategoria = "Sin categoría";

    /// <summary>La categoría escrita o escogida; vacío si es "Sin categoría".</summary>
    private string CategoriaEscrita()
    {
        var texto = ListaCategorias.Text.Trim();
        return string.Equals(texto, SinCategoria, StringComparison.CurrentCultureIgnoreCase) ? "" : texto;
    }

    private async void Eliminar_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await EliminarAsync();
    }

    private async void Activar_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await CambiarActivoAsync();
    }

    private async void Inventario_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await AbrirInventarioAsync();
    }

    private async void VerDesactivados_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado)
            await CambiarVerDesactivadosAsync();
    }

    private void Mas_Click(object sender, RoutedEventArgs e) => MenuMas.IsOpen = !MenuMas.IsOpen;

    private void CerrarMenus() => MenuMas.IsOpen = MenuCategorias.IsOpen = false;

    private async void Importar_Click(object sender, RoutedEventArgs e)
    {
        CerrarMenus();
        await ImportarAsync();
    }

    private async void Categorias_Click(object sender, RoutedEventArgs e)
    {
        CerrarMenus();
        await AbrirCategoriasAsync();
    }

    private void Proveedores_Click(object sender, RoutedEventArgs e)
    {
        CerrarMenus();
        AbrirProveedores();
    }

    private async void Filtro_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        // "Stock bajo" lo filtra el servidor; los de IVA se filtran aquí sobre la lista ya traída.
        if (sender == FiltroStockBajo || _ultimoFiltroServidor != (FiltroStockBajo.IsChecked == true))
            await BuscarAsync();
        else
            MostrarProductos(_enFormulario?.Id);
    }

    private bool _ultimoFiltroServidor;

    private async Task CambiarVerDesactivadosAsync()
    {
        _verDesactivados = !_verDesactivados;
        TextoVerDesactivados.Text = _verDesactivados ? "Ocultar desactivados" : "Ver desactivados";
        await BuscarAsync();
    }

    // ───────────────────────────── Categorías ─────────────────────────────

    /// <summary>Una opción del filtro: Id null = todas; 0 = sin categoría. Cantidad = productos activos en ella.</summary>
    private sealed record OpcionCategoria(int? Id, string Nombre, string Cantidad, bool Escogida);

    // La categoría que se está viendo (null = todas; 0 = sin categoría) y las que hay, con cuántos productos.
    private int? _categoriaFiltrada;
    private List<OpcionCategoria> _opcionesCategoria = [];

    private int? CategoriaFiltrada => _categoriaFiltrada;

    /// <summary>
    /// Llena el menú de categorías (con cuántos productos activos hay en cada una), la lista del formulario
    /// y el número rojo de "Stock bajo". Conserva lo que estaba escogido.
    /// </summary>
    private async Task CargarCategoriasAsync()
    {
        if (_consultas.Canceladas)
            return;

        IReadOnlyList<CategoriaDto> categorias;
        int? sinCategoria = null, stockBajo = null;
        try
        {
            categorias = await _api.ListarCategoriasAsync(_consultas.Token);
            _consultas.Token.ThrowIfCancellationRequested();
            sinCategoria = (await _api.ListarProductosAsync(null, categoriaId: 0, ct: _consultas.Token)).Count;
            _consultas.Token.ThrowIfCancellationRequested();
            stockBajo = (await _api.ListarProductosAsync(null, soloStockBajo: true, ct: _consultas.Token)).Count;
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            categorias = [];
        }
        if (_consultas.Canceladas)
            return;

        // La búsqueda trae máximo 200: si llega al tope, se muestra "200+".
        static string Contar(int? n) => n is not { } valor ? "" : valor >= ClienteApi.MaximoProductosPorBusqueda ? $"{valor}+" : valor.ToString(Colombia);
        var total = categorias.Sum(c => c.CantidadProductos) + (sinCategoria ?? 0);

        var opciones = new List<(int? Id, string Nombre, string Cantidad)>
        {
            (null, "Todas las categorías", sinCategoria is null ? "" : Contar(total)),
            (0, "Sin categoría", Contar(sinCategoria)),
        };
        opciones.AddRange(categorias.Select(c => ((int?)c.Id, c.Nombre, c.CantidadProductos.ToString(Colombia))));
        if (_categoriaFiltrada is { } filtro && filtro != 0 && categorias.All(c => c.Id != filtro))
            _categoriaFiltrada = null; // la borraron
        _opcionesCategoria = opciones.Select(o => new OpcionCategoria(o.Id, o.Nombre, o.Cantidad, false)).ToList();
        PintarCategorias();

        TextoStockBajo.Text = Contar(stockBajo);
        ChipStockBajo.Visibility = stockBajo > 0 ? Visibility.Visible : Visibility.Collapsed;

        var llenando = _llenando;
        _llenando = true; // cambiar la lista del formulario no es un cambio del producto
        try
        {
            var escrita = ListaCategorias.Text;
            ListaCategorias.ItemsSource = new[] { SinCategoria }.Concat(categorias.Select(c => c.Nombre)).ToList();
            ListaCategorias.Text = escrita;
        }
        finally
        {
            _llenando = llenando;
        }
    }

    /// <summary>Marca con chulo la categoría que se está viendo y pone su nombre en el botón.</summary>
    private void PintarCategorias()
    {
        _opcionesCategoria = _opcionesCategoria.Select(o => o with { Escogida = o.Id == _categoriaFiltrada }).ToList();
        ListaOpcionesCategoria.ItemsSource = _opcionesCategoria;
        TextoCategoria.Text = _opcionesCategoria.FirstOrDefault(o => o.Escogida)?.Nombre ?? "Todas las categorías";
    }

    private void BotonCategoria_Click(object sender, RoutedEventArgs e) => MenuCategorias.IsOpen = !MenuCategorias.IsOpen;

    private async void OpcionCategoria_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OpcionCategoria opcion)
            return;
        MenuCategorias.IsOpen = false;
        if (opcion.Id == _categoriaFiltrada)
            return;
        _categoriaFiltrada = opcion.Id;
        PintarCategorias();
        await BuscarAsync();
    }

    private async Task AbrirCategoriasAsync()
    {
        var ventana = new VentanaCategorias(_api) { Owner = Window.GetWindow(this) };
        ventana.ShowDialog();
        if (ventana.HuboCambios)
        {
            await CargarCategoriasAsync();
            await BuscarAsync();
        }
    }

    /// <summary>Proveedores es su propia página: la ventana principal la abre (sale de Productos).</summary>
    private void AbrirProveedores() => ProveedoresPedidos?.Invoke();

    /// <summary>Se pidió ver los proveedores (F9 o Más opciones).</summary>
    public event Action? ProveedoresPedidos;

    // ───────────────────────────── Lista ─────────────────────────────

    private async Task BuscarAsync(int? seleccionarId = null)
    {
        if (_consultas.Canceladas)
            return;

        _ultimaBusqueda = CajaBusqueda.Text;
        seleccionarId ??= _enFormulario?.Id;
        _cargando = true;
        try
        {
            _ultimoFiltroServidor = FiltroStockBajo.IsChecked == true;
            var productos = await _api.ListarProductosAsync(CajaBusqueda.Text, _verDesactivados,
                _ultimoFiltroServidor, CategoriaFiltrada, ct: _consultas.Token);
            if (_consultas.Canceladas)
                return;

            _productos = productos;
            _sinConexion = false;
            MostrarProductos(seleccionarId);
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas)
                MostrarError("No se pudo cargar la lista: " + ex.Message);
        }
        finally
        {
            _cargando = false;
        }
    }

    /// <summary>
    /// Vuelve a pedir la lista con la última búsqueda, para ver lo que cambiaron otras cajas. No suena ni
    /// cambia el mensaje (salvo si se pierde o vuelve la conexión) y conserva el producto escogido.
    /// </summary>
    private async Task ActualizarEnSilencioAsync()
    {
        if (_consultas.Canceladas || _cargando || _ocupado || !IsLoaded || !IsVisible)
            return;

        _cargando = true;
        try
        {
            var productos = await _api.ListarProductosAsync(_ultimaBusqueda, _verDesactivados,
                _ultimoFiltroServidor, CategoriaFiltrada, ct: _consultas.Token);
            if (_consultas.Canceladas)
                return;

            if (!_productos.SequenceEqual(productos))
            {
                _productos = productos;
                MostrarProductos(_enFormulario?.Id);
            }
            if (_sinConexion)
            {
                _sinConexion = false;
                MostrarInfo("Se recuperó la conexión con el servidor.");
            }
        }
        catch (OperationCanceledException) when (_consultas.Canceladas)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            if (!_consultas.Canceladas && !_sinConexion)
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

    /// <summary>Pone en la lista los productos que pasan el filtro de IVA y deja escogido el indicado.</summary>
    private void MostrarProductos(int? seleccionarId)
    {
        Func<ProductoDto, bool> pasa = FiltroExentos.IsChecked == true ? p => p.PorcentajeIva == 0
            : Filtro5.IsChecked == true ? p => p.PorcentajeIva == 5
            : Filtro19.IsChecked == true ? p => p.PorcentajeIva == 19
            : _ => true;
        var filas = _productos.Where(pasa).Select(p => new FilaProducto(p)).ToList();

        // Mientras se crea un producto nuevo, la lista no escoge ninguno. Si no, queda escogido el indicado
        // (o el primero, si no hay cambios sin guardar).
        FilaProducto? fila = null;
        if (!_modoNuevo)
        {
            fila = filas.FirstOrDefault(f => f.Producto.Id == seleccionarId);
            if (fila is null && !_sucio)
                fila = filas.FirstOrDefault();
        }

        _cambiandoSeleccion = true;
        try
        {
            ListaProductos.ItemsSource = filas;
            ListaProductos.SelectedItem = fila;
            if (fila is not null)
                ListaProductos.ScrollIntoView(fila);
        }
        finally
        {
            _cambiandoSeleccion = false;
        }

        // El formulario sigue al escogido (con los datos al día), salvo que tenga cambios sin guardar.
        if (!_sucio && !_modoNuevo)
        {
            if (fila is not null && fila.Producto != _enFormulario)
                Llenar(fila.Producto);
            else if (fila is null && _enFormulario is not null)
            {
                Llenar(null);
                _modoNuevo = false; // la lista está vacía: cuando vuelva a tener productos, escoge uno
            }
        }

        // Subtítulo y mensaje de lista vacía.
        var activos = _productos.Count(p => p.Activo);
        var desactivados = _productos.Count - activos;
        var maximo = _productos.Count >= ClienteApi.MaximoProductosPorBusqueda ? " (los primeros; escriba para buscar otros)" : "";
        var buscando = !string.IsNullOrWhiteSpace(_ultimaBusqueda);
        TextoSubtitulo.Text = (buscando
                                  ? (activos == 1 ? "1 producto encontrado" : $"{activos} productos encontrados")
                                  : (activos == 1 ? "1 producto activo" : $"{activos} productos activos")) +
                              (_verDesactivados ? $" · {desactivados} desactivados" : "") + maximo;
        TextoListaVacia.Text = FiltroStockBajo.IsChecked == true
            ? "Ningún producto está en stock bajo.\n(Solo salen los que tienen un mínimo y llegaron a él.)"
            : "No se encontraron productos.\nPresione F2 para crear uno nuevo.";
        TextoListaVacia.Visibility = filas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private ProductoDto? _seleccionAnterior;

    private void ListaProductos_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var fila = ListaProductos.SelectedItem as FilaProducto;
        if (_cambiandoSeleccion)
        {
            _seleccionAnterior = fila?.Producto;
            return;
        }
        if (fila is null || fila.Producto.Id == _enFormulario?.Id)
            return;

        if (!ConfirmarDescartar())
        {
            _cambiandoSeleccion = true;
            ListaProductos.SelectedItem = ListaProductos.Items.OfType<FilaProducto>().FirstOrDefault(f => f.Producto.Id == _seleccionAnterior?.Id);
            _cambiandoSeleccion = false;
            return;
        }
        _seleccionAnterior = fila.Producto;
        Llenar(fila.Producto);
    }

    // ───────────────────────────── Formulario ─────────────────────────────

    private void Campo_Cambio(object sender, RoutedEventArgs e)
    {
        if (_llenando)
            return;
        _sucio = true;
        if (ReferenceEquals(sender, CasillaGranel))
            ActualizarFicha();
        ActualizarMargen();
    }

    private void NuevoProducto(string? codigo)
    {
        _cambiandoSeleccion = true;
        ListaProductos.SelectedItem = null;
        _cambiandoSeleccion = false;
        Llenar(null);
        CajaCodigo.Text = codigo ?? "";
        _sucio = codigo is not null;
        CajaNombre.Focus();
        CajaNombre.SelectAll();
    }

    private void Deshacer()
    {
        _sucio = false;
        _codigoNuevo = null;
        if (_enFormulario is null && ListaProductos.Items.OfType<FilaProducto>().FirstOrDefault() is { } primera)
        {
            _cambiandoSeleccion = true;
            ListaProductos.SelectedItem = primera;
            _cambiandoSeleccion = false;
            Llenar(primera.Producto);
        }
        else
        {
            Llenar(_enFormulario);
        }
        MostrarInfo("Se deshicieron los cambios.");
        CajaBusqueda.Focus();
    }

    /// <summary>Pone el producto en el formulario (o lo deja en blanco para uno nuevo).</summary>
    private void Llenar(ProductoDto? producto)
    {
        _llenando = true;
        try
        {
            _enFormulario = producto;
            _modoNuevo = producto is null;
            LimpiarErrores();
            TextoTituloFormulario.Text = producto is null ? "NUEVO PRODUCTO" : "EDITAR PRODUCTO";

            IvaOtro.Visibility = Visibility.Collapsed;
            // Un producto nuevo de un negocio que no cobra IVA queda en 0 % (el campo ni se ve).
            var iva = producto?.PorcentajeIva ?? (AjustesPrograma.CobraIva ? 19m : 0m);
            var opcion = iva switch { 0m => Iva0, 5m => Iva5, 19m => Iva19, _ => null };
            if (opcion is null)
            {
                IvaOtro.Content = $"{iva:0.##} %";
                IvaOtro.Tag = iva;
                IvaOtro.Visibility = Visibility.Visible;
                opcion = IvaOtro;
            }
            opcion.IsChecked = true;

            if (producto is null)
            {
                CajaCodigo.Text = CajaNombre.Text = CajaPrecio.Text = CajaCosto.Text = "";
                CasillaGranel.IsChecked = false;
                CajaStock.Text = "0";
                CajaStockMinimo.Text = "0";
                ListaCategorias.Text = SinCategoria;
                BotonActivar.Visibility = Visibility.Collapsed;
            }
            else
            {
                CajaCodigo.Text = producto.CodigoBarras;
                CajaNombre.Text = producto.Nombre;
                CajaPrecio.Text = Numeros.MostrarPrecio(producto.PrecioVenta);
                CajaCosto.Text = Numeros.MostrarPrecio(producto.Costo);
                CajaStock.Text = Numeros.MostrarCantidad(producto.Stock);
                CajaStockMinimo.Text = Numeros.MostrarCantidad(producto.StockMinimo);
                CasillaGranel.IsChecked = producto.EsGranel || producto.CodigoBalanza is not null;
                ListaCategorias.Text = string.IsNullOrWhiteSpace(producto.Categoria) ? SinCategoria : producto.Categoria;
                BotonActivar.Visibility = Visibility.Visible;
                TextoBotonActivar.Text = producto.Activo ? "Desactivar" : "Activar";
                BotonActivar.Foreground = (Brush)FindResource(producto.Activo ? "Rojo" : "Exito");
            }
            var nuevo = producto is null;
            ListaProveedores.SelectedValue = producto?.ProveedorId ?? 0;
            Grid.SetColumn(BotonGuardar, nuevo ? 0 : 2);
            Grid.SetColumnSpan(BotonGuardar, nuevo ? 3 : 1);
            CajaStock.IsReadOnly = !nuevo;
            CajaStock.IsTabStop = nuevo;
            EtiquetaStock.Text = nuevo ? "Stock inicial" : "Stock actual";
            BotonInventarioFicha.Visibility = nuevo ? Visibility.Collapsed : Visibility.Visible;
            _sucio = false;
            ActualizarFicha();
            ActualizarMargen();
        }
        finally
        {
            _llenando = false;
        }
    }

    private decimal IvaEscogido =>
        Iva0.IsChecked == true ? 0m : Iva5.IsChecked == true ? 5m : IvaOtro.IsChecked == true && IvaOtro.Tag is decimal otro ? otro : 19m;

    private void ActualizarFicha()
    {
        var granel = CasillaGranel.IsChecked == true;
        EtiquetaPrecio.Text = "Precio de venta" + (granel ? " por kg" : "") + (AjustesPrograma.CobraIva ? " (con IVA)" : "");
        EtiquetaCosto.Text = granel ? "Costo por kg" : "Costo";
        UnidadStock.Visibility = UnidadMinimo.Visibility = granel ? Visibility.Visible : Visibility.Collapsed;
        AyudaGranel.Text = granel ? "Se vende por peso con F10 o con la báscula." : "Para productos que se pesan.";
        EstadoFicha.Visibility = _enFormulario is null ? Visibility.Collapsed : Visibility.Visible;
        var inactivo = _enFormulario is { Activo: false };
        TextoEstadoFicha.Text = inactivo ? "Inactivo" : granel ? "Granel" : "Activo";
        EstadoFicha.Background = (Brush)FindResource(inactivo ? "RojoSuave" : granel ? "AcentoMuySuave" : "Chip");
        TextoEstadoFicha.Foreground = (Brush)FindResource(inactivo ? "Rojo" : granel ? "AcentoTexto" : "Exito");
    }

    private void ActualizarMargen()
    {
        if (TextoMargen is null)
            return;
        if (!Numeros.IntentarLeerPrecio(CajaPrecio.Text, out var precio) || precio <= 0)
        {
            TarjetaMargen.Visibility = Visibility.Collapsed;
            return;
        }
        var costo = Numeros.IntentarLeerPrecio(CajaCosto.Text, out var c) ? c : 0m;
        var baseSinIva = BaseSinIva(precio, IvaEscogido);
        var margen = baseSinIva - costo;
        var porcentaje = baseSinIva > 0 ? margen / baseSinIva * 100m : 0m;
        var unidad = CasillaGranel.IsChecked == true ? "kg" : "unidad";
        TextoMargen.Text = $"{(margen < 0 ? "Pérdida" : "Ganancia")} {Pesos(Math.Abs(margen))} por {unidad} ({Math.Abs(porcentaje):0.#} %)";
        TextoMargen.Foreground = (Brush)FindResource(margen < 0 ? "Rojo" : "Exito");
        TarjetaMargen.Background = margen < 0 ? (Brush)FindResource("RojoSuave") : Brushes.Honeydew;
        TextoBaseSinIva.Text = AjustesPrograma.CobraIva ? $"Precio sin IVA {Pesos(baseSinIva)}" : "";
        TextoBaseSinIva.Visibility = AjustesPrograma.VerIva;
        TarjetaMargen.Visibility = Visibility.Visible;
    }

    private static decimal BaseSinIva(decimal precio, decimal tasa) =>
        CalculadoraVenta.CalcularLinea(precio, 1m, AjustesPrograma.CobraIva ? tasa : 0m).Base;

    /// <summary>Si hay cambios sin guardar, pregunta si se pueden perder.</summary>
    private bool ConfirmarDescartar()
    {
        if (!_sucio)
            return true;
        var cual = _enFormulario is null ? "el producto nuevo" : $"«{_enFormulario.Nombre}»";
        var descartar = MessageBox.Show(Window.GetWindow(this)!, $"Hay cambios sin guardar en {cual}. ¿Descartarlos?",
            "Cambios sin guardar", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (descartar)
        {
            _sucio = false;
            _codigoNuevo = null;
        }
        return descartar;
    }

    private async Task GuardarAsync()
    {
        if (_ocupado)
            return;

        LimpiarErrores();
        if (!LeerFormulario(out var datos))
            return;

        var baseSinIva = BaseSinIva(datos.PrecioVenta, datos.PorcentajeIva);
        if (datos.Costo > baseSinIva &&
            MessageBox.Show(Window.GetWindow(this)!,
                $"El costo ({Pesos(datos.Costo)}) supera el precio sin IVA ({Pesos(baseSinIva)}).\n\n¿Guardar de todas formas?",
                "Revisar precio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var existente = _enFormulario;
        ProductoDto? paraLaCaja = null;
        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            var guardado = existente is null
                ? await _api.CrearProductoAsync(datos)
                : await _api.ActualizarProductoAsync(existente.Id, datos);
            HuboCambios = true;
            _sucio = false;

            // Creado con el código que venía de la caja: vuelve a la venta y lo agrega.
            if (existente is null && _codigoNuevo is not null && guardado.CodigoBarras == _codigoNuevo)
            {
                _codigoNuevo = null;
                paraLaCaja = guardado; // se avisa al final, cuando la página ya no está ocupada
                return;
            }
            _codigoNuevo = null;

            // Un producto nuevo se busca por su código, para que aparezca en la lista.
            if (existente is null)
                CajaBusqueda.Text = guardado.CodigoBarras;
            if (CategoriaFiltrada is { } filtro && filtro != (guardado.CategoriaId ?? 0))
                _categoriaFiltrada = null; // Todas (CargarCategoriasAsync lo pinta)
            await CargarCategoriasAsync(); // pudo crearse una categoría nueva
            _enFormulario = guardado;
            _modoNuevo = false;
            await BuscarAsync(guardado.Id);
            Llenar(guardado);
            MostrarInfo(existente is null ? $"Se creó «{guardado.Nombre}»." : $"Se guardaron los cambios de «{guardado.Nombre}».");
        }
        catch (ErrorApiException ex)
        {
            if (ex.Errores.Count > 0)
                MostrarErrores(ex.Errores);
            else
                ErrorGeneral.Text = ex.Message;
            SystemSounds.Beep.Play();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorGeneral.Text = "No se pudo conectar con el servidor. Revise la red e intente de nuevo.\n" +
                                "(Si sale que el código ya existe, es porque alcanzó a guardarse: búsquelo).";
            SystemSounds.Beep.Play();
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
            if (paraLaCaja is not null)
                CreadoDesdeCaja?.Invoke(paraLaCaja);
        }
    }

    /// <summary>Lee y revisa lo que se escribió. Si algo está mal, lo marca y devuelve false.</summary>
    private bool LeerFormulario(out GuardarProductoDto datos)
    {
        var errores = new Dictionary<string, string[]>();

        if (!Numeros.IntentarLeerPrecio(CajaPrecio.Text, out var precio))
            errores[nameof(GuardarProductoDto.PrecioVenta)] = [string.IsNullOrWhiteSpace(CajaPrecio.Text)
                ? "Escriba el precio de venta."
                : "Precio no válido. Escríbalo sin letras, por ejemplo 2800 o 2.800 (use coma para centavos)."];

        var costo = 0m;
        if (!string.IsNullOrWhiteSpace(CajaCosto.Text) && !Numeros.IntentarLeerPrecio(CajaCosto.Text, out costo))
            errores[nameof(GuardarProductoDto.Costo)] = ["Costo no válido. Escríbalo sin letras, por ejemplo 2100 o 2.100."];

        var stock = 0m;
        if (_enFormulario is null && !string.IsNullOrWhiteSpace(CajaStock.Text) && !Numeros.IntentarLeerStock(CajaStock.Text, out stock))
            errores[nameof(GuardarProductoDto.Stock)] = ["Inventario no válido. Ejemplo: 24, o 12,5 para productos por peso (máximo 3 decimales)."];

        var minimo = 0m;
        if (!string.IsNullOrWhiteSpace(CajaStockMinimo.Text)
            && (!Numeros.IntentarLeerStock(CajaStockMinimo.Text, out minimo) || minimo < 0))
            errores[nameof(GuardarProductoDto.StockMinimo)] = ["Mínimo no válido. Ejemplo: 5, o 2,5 para productos por peso (0 = no avisar)."];

        // El stock existente se ajusta desde Inventario. La versión protege las ediciones de la ficha.
        datos = new GuardarProductoDto(
            CajaCodigo.Text.Trim(),
            CajaNombre.Text.Trim(),
            precio,
            costo,
            IvaEscogido,
            stock,
            _enFormulario?.Activo ?? true,
            Version: _enFormulario?.Version,
            StockMinimo: minimo,
            EsGranel: CasillaGranel.IsChecked == true,
            Categoria: CategoriaEscrita(),       // vacío = sin categoría; si es nueva, se crea
            ProveedorId: ListaProveedores.SelectedValue as int?);

        foreach (var (campo, mensajes) in datos.Validar(precioAnterior: _enFormulario?.PrecioVenta))
            errores.TryAdd(campo, mensajes);

        if (errores.Count == 0)
            return true;

        MostrarErrores(errores);
        SystemSounds.Beep.Play();
        return false;
    }

    /// <summary>Pone cada mensaje debajo de su campo y lleva el cursor al primero con error.</summary>
    private void MostrarErrores(IReadOnlyDictionary<string, string[]> errores)
    {
        var otros = new List<string>();
        foreach (var (campo, mensajes) in errores)
        {
            var texto = string.Join(" ", mensajes);
            switch (campo.ToLowerInvariant())
            {
                case "codigobarras": ErrorCodigo.Text = texto; break;
                case "nombre": ErrorNombre.Text = texto; break;
                case "precioventa" or "costo": ErrorPrecio.Text = (ErrorPrecio.Text + " " + texto).Trim(); break;
                case "stock" or "stockminimo": ErrorStock.Text = (ErrorStock.Text + " " + texto).Trim(); break;
                default: otros.Add(texto); break;
            }
        }
        if (otros.Count > 0)
            ErrorGeneral.Text = string.Join("\n", otros);

        TextBox? primero = ErrorCodigo.Text.Length > 0 ? CajaCodigo
            : ErrorNombre.Text.Length > 0 ? CajaNombre
            : ErrorPrecio.Text.Length > 0 ? (errores.Keys.Any(k => k.Equals("costo", StringComparison.OrdinalIgnoreCase))
                                             && !errores.Keys.Any(k => k.Equals("precioventa", StringComparison.OrdinalIgnoreCase)) ? CajaCosto : CajaPrecio)
            : ErrorStock.Text.Length > 0 ? CajaStock : null;
        if (primero is not null)
        {
            primero.Focus();
            primero.SelectAll();
        }
    }

    private void LimpiarErrores()
    {
        foreach (var etiqueta in new[] { ErrorCodigo, ErrorNombre, ErrorPrecio, ErrorStock, ErrorGeneral })
            etiqueta.Text = "";
    }

    // ───────────────────────────── Acciones ─────────────────────────────

    /// <summary>Inventario del producto escogido: llegada de mercancía, conteo, pérdidas e historial.</summary>
    private async Task AbrirInventarioAsync()
    {
        if (_enFormulario is not { } producto)
        {
            MostrarError("Escoja un producto de la lista para ver su inventario.");
            return;
        }
        if (!ConfirmarDescartar())
            return;

        var ventana = new VentanaInventario(_api, producto) { Owner = Window.GetWindow(this) };
        ventana.ShowDialog();
        if (ventana.HuboCambios)
        {
            HuboCambios = true;
            await BuscarAsync(producto.Id);
            if (_consultas.Canceladas)
                return;

            if (_productos.FirstOrDefault(p => p.Id == producto.Id) is { } actual)
                Llenar(actual);
            MostrarInfo($"Se actualizó el inventario de «{producto.Nombre}».");
        }
    }

    /// <summary>Importar productos desde Excel (crea los nuevos y actualiza los que existen).</summary>
    private async Task ImportarAsync()
    {
        if (!ConfirmarDescartar())
            return;
        var ventana = new VentanaImportarProductos(_api) { Owner = Window.GetWindow(this) };
        ventana.ShowDialog();
        if (ventana.HuboCambios)
        {
            HuboCambios = true;
            await CargarCategoriasAsync();
            await BuscarAsync();
            if (!_consultas.Canceladas)
                MostrarInfo("Productos importados. La lista está al día.");
        }
    }

    /// <summary>Desactiva el producto escogido, o lo vuelve a activar si estaba desactivado.</summary>
    private async Task CambiarActivoAsync()
    {
        if (_enFormulario is not { } producto)
        {
            MostrarError("Escoja un producto de la lista.");
            return;
        }
        if (!ConfirmarDescartar())
            return;

        var pregunta = producto.Activo
            ? $"¿Desactivar «{producto.Nombre}»?\n\nYa no se podrá vender ni aparecerá en las búsquedas. " +
              "No se borra: sus ventas anteriores se conservan y se puede volver a activar (F5 para verlo)."
            : $"¿Volver a activar «{producto.Nombre}»?\n\nSe podrá vender otra vez.";
        if (MessageBox.Show(Window.GetWindow(this)!, pregunta, producto.Activo ? "Desactivar producto" : "Activar producto",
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
            // Un desactivado solo se ve con "Ver desactivados": se activa esa vista para no perderlo de vista.
            if (producto.Activo && !_verDesactivados)
            {
                _verDesactivados = true;
                TextoVerDesactivados.Text = "Ocultar desactivados";
            }
            _enFormulario = null;
            await BuscarAsync(producto.Id);
            if (_productos.FirstOrDefault(p => p.Id == producto.Id) is { } nuevo)
                Llenar(nuevo);
            MostrarInfo(mensaje);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cambiar el producto: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    /// <summary>
    /// Borra el producto para siempre (uno creado por error). El servidor no deja si ya se vendió: entonces se
    /// ofrece desactivarlo.
    /// </summary>
    private async Task EliminarAsync()
    {
        if (_enFormulario is not { } producto)
        {
            MostrarError("Escoja un producto de la lista.");
            return;
        }
        if (!ConfirmarDescartar())
            return;
        var dueno = Window.GetWindow(this)!;
        if (MessageBox.Show(dueno, $"¿Eliminar «{producto.Nombre}» para siempre?\n\nSe borra el producto y su historial de inventario. " +
                "No se puede deshacer. Solo se puede si nunca se ha vendido.",
                "Eliminar producto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        try
        {
            await _api.EliminarProductoAsync(producto.Id);
            HuboCambios = true;
            _enFormulario = null;
            Llenar(null);
            await BuscarAsync();
            await CargarCategoriasAsync();
            MostrarInfo($"Se eliminó «{producto.Nombre}».");
        }
        catch (ErrorApiException ex) when (ex.Titulo == Problemas.ProductoConVentas)
        {
            _ocupado = false;
            if (producto.Activo && MessageBox.Show(dueno, ex.Message + "\n\n¿Desactivarlo ahora?", "No se puede eliminar",
                    MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) == MessageBoxResult.Yes)
            {
                try
                {
                    await _api.DesactivarProductoAsync(producto.Id);
                HuboCambios = true;
                await BuscarAsync(producto.Id);
                MostrarInfo($"Se desactivó «{producto.Nombre}».");
                }
                catch (Exception otro) when (otro is HttpRequestException or TaskCanceledException or ErrorApiException)
                {
                    MostrarError("No se pudo desactivar: " + otro.Message);
                }
            }
            else
                MostrarError(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

    private static string Pesos(decimal valor) => valor.ToString("C0", Colombia);

    private void MostrarInfo(string mensaje)
    {
        BordeMensaje.Background = (Brush)FindResource("AcentoMuySuave");
        TextoMensaje.Foreground = (Brush)FindResource("AcentoTexto");
        TextoMensaje.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        SystemSounds.Beep.Play();
        BordeMensaje.Background = (Brush)FindResource("RojoSuave");
        TextoMensaje.Foreground = (Brush)FindResource("Rojo");
        TextoMensaje.Text = mensaje;
    }

    /// <summary>Una fila de la lista.</summary>
    public sealed record FilaProducto(ProductoDto Producto)
    {
        public string Codigo => Producto.CodigoBarras;
        public string Nombre => Producto.Nombre;
        public string Categoria => string.IsNullOrWhiteSpace(Producto.Categoria) ? "—" : Producto.Categoria;
        public string Precio => Producto.PrecioVenta.ToString("C0", Colombia);
        public string Iva => $"{Producto.PorcentajeIva:0.##} %";
        public string Stock => Producto.Stock.ToString("0.###", Colombia);
        public bool StockEnRojo => Producto.Stock <= 0 || (Producto.Activo && Producto.StockBajo);
        public bool Activo => Producto.Activo;
        public string Estado => !Producto.Activo ? "Desactivado" : Producto.StockBajo ? "Pedir" : "Activo";
    }
}
