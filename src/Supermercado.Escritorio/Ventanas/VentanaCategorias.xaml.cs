using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Productos;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Ventanas;

/// <summary>
/// Categorías de productos (F8 en Productos), como tarjeta sobre la caja oscurecida: buscar, crear y renombrar
/// escribiendo en la misma lista, y eliminar. Al eliminar una con productos se pregunta a cuál pasarlos
/// (o dejarlos sin categoría); los productos nunca se borran.
/// </summary>
public partial class VentanaCategorias : Window
{
    private readonly ClienteApi _api;
    private IReadOnlyList<CategoriaDto> _todas = [];

    // Productos que no tienen categoría (fila fija "Sin categoría", Id 0: no se renombra ni se elimina).
    private int _sinCategoria;
    private bool _ocupado;

    // Editor de nombre: abierto o no, y si es para renombrar (la categoría) o para una nueva (null).
    private bool _editando;
    private CategoriaDto? _renombrando;

    // Categoría que se está por eliminar (con la capa de "¿a dónde pasar los productos?").
    private CategoriaDto? _eliminando;

    /// <summary>Una fila de la lista.</summary>
    public sealed record FilaCategoria(CategoriaDto Dato)
    {
        public string Nombre => Dato.Nombre;
        public string TextoProductos => Dato.CantidadProductos == 1 ? "1 producto" : $"{Dato.CantidadProductos} productos";

        /// <summary>La fila fija "Sin categoría": donde quedan los productos a los que no se les asigna ninguna.</summary>
        public bool EsSinCategoria => Dato.Id == 0;
        public FontStyle Estilo => EsSinCategoria ? FontStyles.Italic : FontStyles.Normal;
    }

    /// <summary>Una opción de destino al eliminar: otra categoría o "sin categoría" (Id null).</summary>
    public sealed record OpcionDestino(int? Id, string Texto);

    public VentanaCategorias(ClienteApi api)
    {
        InitializeComponent();
        _api = api;
    }

    /// <summary>True si se creó, renombró o eliminó alguna (la lista de productos se actualiza).</summary>
    public bool HuboCambios { get; private set; }

    private CategoriaDto? Seleccionada => ListaCategorias.SelectedItem is FilaCategoria { EsSinCategoria: false } fila ? fila.Dato : null;

    private bool SinCategoriaEscogida => ListaCategorias.SelectedItem is FilaCategoria { EsSinCategoria: true };

    private void Window_SourceInitialized(object? sender, EventArgs e) => Superpuesta.CubrirDueno(this);

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        CajaBuscar.Focus();
        await CargarAsync();
    }

    // ───────────────────────────── Lista ─────────────────────────────

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            _todas = await _api.ListarCategoriasAsync();
            _sinCategoria = (await _api.ListarProductosAsync(null, categoriaId: 0)).Count;
            Filtrar(seleccionarId);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudieron cargar las categorías: " + ex.Message);
        }
    }

    private void Filtrar(int? seleccionarId = null)
    {
        seleccionarId ??= (ListaCategorias.SelectedItem as FilaCategoria)?.Dato.Id;
        var buscar = CajaBuscar.Text.Trim();
        var filas = _todas
            .Where(c => buscar.Length == 0 || c.Nombre.Contains(buscar, StringComparison.CurrentCultureIgnoreCase))
            .Select(c => new FilaCategoria(c))
            .ToList();
        if (buscar.Length == 0 || "Sin categoría".Contains(buscar, StringComparison.CurrentCultureIgnoreCase))
            filas.Add(new FilaCategoria(new CategoriaDto(0, "Sin categoría", _sinCategoria)));
        ListaCategorias.ItemsSource = filas;
        var fila = filas.FirstOrDefault(f => f.Dato.Id == seleccionarId) ?? filas.FirstOrDefault();
        ListaCategorias.SelectedItem = fila;
        if (fila is not null)
            ListaCategorias.ScrollIntoView(fila);

        TextoCantidad.Text = _todas.Count == 1 ? "1 categoría" : $"{_todas.Count} categorías";
        TextoListaVacia.Visibility = filas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoListaVacia.Text = _todas.Count == 0
            ? "Todavía no hay categorías. F2 para crear una (o escríbala al modificar un producto)."
            : "Ninguna categoría coincide con la búsqueda. F2 para crearla.";
    }

    private void CajaBuscar_TextChanged(object sender, TextChangedEventArgs e) => Filtrar();

    private static void Mover(ListBox lista, int paso)
    {
        if (lista.Items.Count == 0)
            return;
        lista.SelectedIndex = Math.Clamp(lista.SelectedIndex + paso, 0, lista.Items.Count - 1);
        lista.ScrollIntoView(lista.SelectedItem);
    }

    // ───────────────────────────── Teclas ─────────────────────────────

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_ocupado)
        {
            e.Handled = true;
            return;
        }

        // Preguntando a dónde pasar los productos.
        if (_eliminando is not null)
        {
            switch (e.Key)
            {
                case Key.Escape: CerrarEliminar(); break;
                case Key.Enter: Lanzar(ConfirmarEliminarAsync); break;
                case Key.Up: Mover(ListaDestino, -1); break;
                case Key.Down: Mover(ListaDestino, 1); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        // Escribiendo el nombre.
        if (_editando)
        {
            switch (e.Key)
            {
                case Key.Escape: CerrarEditor(); break;
                case Key.Enter: Lanzar(GuardarAsync); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.F2: AbrirEditor(null); break;
            case Key.Enter when Seleccionada is { } escogida: AbrirEditor(escogida); break;
            case Key.Enter when SinCategoriaEscogida:
                MostrarInfo("«Sin categoría» no se renombra: ahí quedan los productos a los que no se les asigna ninguna.");
                break;
            case Key.Delete when CajaBuscar.Text.Length == 0 || !CajaBuscar.IsKeyboardFocusWithin: Lanzar(EliminarAsync); break;
            case Key.Escape: Close(); break;
            case Key.Up: Mover(ListaCategorias, -1); break;
            case Key.Down: Mover(ListaCategorias, 1); break;
            default: return;
        }
        e.Handled = true;
    }

    // ───────────────────────────── Crear y renombrar ─────────────────────────────

    /// <summary>Abre la fila para escribir el nombre: nueva (null) o renombrar la escogida.</summary>
    private void AbrirEditor(CategoriaDto? renombrar)
    {
        _editando = true;
        _renombrando = renombrar;
        IconoEditor.Text = renombrar is null ? "" : ""; // + o lápiz
        // Si se buscó algo que no existe, la nueva empieza con ese texto.
        CajaNombre.Text = renombrar?.Nombre ?? (ListaCategorias.Items.Count == 0 ? CajaBuscar.Text.Trim() : "");
        CajaNombre.MaxLength = GuardarCategoriaDto.MaximoNombre;
        PanelEditor.Visibility = Visibility.Visible;
        MostrarInfo(renombrar is null
            ? "Escriba el nombre de la nueva categoría (por ejemplo: Lácteos, Aseo, Bebidas)."
            : $"Nuevo nombre para «{renombrar.Nombre}». Sus productos la conservan.");
        CajaNombre.Focus();
        CajaNombre.SelectAll();
    }

    private void CerrarEditor()
    {
        _editando = false;
        _renombrando = null;
        PanelEditor.Visibility = Visibility.Collapsed;
        TextoEstado.Text = "";
        CajaBuscar.Focus();
    }

    private async Task GuardarAsync()
    {
        var nombre = CajaNombre.Text;
        if (GuardarCategoriaDto.Limpiar(nombre).Length == 0)
        {
            MostrarError("Escriba el nombre de la categoría.");
            CajaNombre.Focus();
            return;
        }

        _ocupado = true;
        try
        {
            var renombrada = _renombrando;
            var guardada = await _api.GuardarCategoriaAsync(renombrada?.Id, nombre);
            HuboCambios = true;
            CerrarEditor();
            CajaBuscar.Text = "";
            await CargarAsync(guardada.Id);
            MostrarInfo(renombrada is null ? $"Se creó «{guardada.Nombre}»." : $"Ahora se llama «{guardada.Nombre}».");
        }
        catch (ErrorApiException ex)
        {
            MostrarError(ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message);
            CajaNombre.Focus();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            MostrarError("No se pudo guardar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    // ───────────────────────────── Eliminar ─────────────────────────────

    private async Task EliminarAsync()
    {
        if (SinCategoriaEscogida)
        {
            MostrarInfo("«Sin categoría» no se elimina: ahí quedan los productos a los que no se les asigna ninguna.");
            return;
        }
        if (Seleccionada is not { } categoria)
            return;

        // Sin productos: solo se confirma.
        if (categoria.CantidadProductos == 0)
        {
            if (MessageBox.Show(this, $"¿Eliminar la categoría «{categoria.Nombre}»? No tiene productos.", "Eliminar categoría",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                await EliminarDeVerdadAsync(categoria, null);
            return;
        }

        // Con productos: a dónde pasarlos.
        _eliminando = categoria;
        TextoPreguntaEliminar.Text = $"¿Eliminar «{categoria.Nombre}»? Tiene " +
                                     (categoria.CantidadProductos == 1 ? "1 producto." : $"{categoria.CantidadProductos} productos.");
        var opciones = new List<OpcionDestino> { new(null, "Dejarlos sin categoría") };
        opciones.AddRange(_todas.Where(c => c.Id != categoria.Id).Select(c => new OpcionDestino(c.Id, "Pasarlos a «" + c.Nombre + "»")));
        ListaDestino.ItemsSource = opciones;
        ListaDestino.SelectedIndex = 0;
        CapaEliminar.Visibility = Visibility.Visible;
    }

    private void CerrarEliminar()
    {
        _eliminando = null;
        CapaEliminar.Visibility = Visibility.Collapsed;
        CajaBuscar.Focus();
    }

    private async Task ConfirmarEliminarAsync()
    {
        if (_eliminando is not { } categoria)
            return;
        var destino = (ListaDestino.SelectedItem as OpcionDestino)?.Id;
        CerrarEliminar();
        await EliminarDeVerdadAsync(categoria, destino);
    }

    private async Task EliminarDeVerdadAsync(CategoriaDto categoria, int? pasarA)
    {
        _ocupado = true;
        try
        {
            await _api.EliminarCategoriaAsync(categoria.Id, pasarA);
            HuboCambios = true;
            await CargarAsync(pasarA);
            var adonde = pasarA is { } id
                ? $"sus productos pasaron a «{_todas.FirstOrDefault(c => c.Id == id)?.Nombre}»"
                : "sus productos quedaron sin categoría";
            MostrarInfo(categoria.CantidadProductos == 0 ? $"Se eliminó «{categoria.Nombre}»." : $"Se eliminó «{categoria.Nombre}»; {adonde}.");
        }
        catch (ErrorApiException ex)
        {
            MostrarError("No se pudo eliminar: " + (ex.Errores.Count > 0 ? string.Join(" ", ex.Errores.Values.SelectMany(v => v)) : ex.Message));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            MostrarError("No se pudo eliminar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    // ───────────────────────────── Botones y ayudantes ─────────────────────────────

    private void Nueva_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && _eliminando is null)
            AbrirEditor(null);
    }

    private void Renombrar_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && _eliminando is null && Seleccionada is { } categoria)
            AbrirEditor(categoria);
    }

    private void Eliminar_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && !_editando && _eliminando is null)
            Lanzar(EliminarAsync);
    }

    private void ListaCategorias_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!_ocupado && _eliminando is null && Seleccionada is { } categoria)
            AbrirEditor(categoria);
    }

    private void ConfirmarEliminar_Click(object sender, RoutedEventArgs e) => Lanzar(ConfirmarEliminarAsync);

    private void CancelarEliminar_Click(object sender, RoutedEventArgs e) => CerrarEliminar();

    private void Volver_Click(object sender, RoutedEventArgs e) => Close();

    private async void Lanzar(Func<Task> tarea)
    {
        try
        {
            await tarea();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError(ex.Message);
        }
    }

    private void MostrarInfo(string mensaje)
    {
        TextoEstado.Foreground = (Brush)FindResource("TextoSuave");
        TextoEstado.Text = mensaje;
    }

    private void MostrarError(string mensaje)
    {
        System.Media.SystemSounds.Beep.Play();
        TextoEstado.Foreground = (Brush)FindResource("Rojo");
        TextoEstado.Text = mensaje;
    }
}
