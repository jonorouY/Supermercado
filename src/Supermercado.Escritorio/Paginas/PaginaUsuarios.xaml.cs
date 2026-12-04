using System.Media;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Supermercado.Contratos.Usuarios;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Paginas;

/// <summary>
/// Usuarios (Ctrl+U, solo administrador): la lista a la izquierda y el formulario del escogido a la derecha.
/// Se crean cajeros y administradores, se les cambia el rol, se les pone una contraseña nueva si la olvidaron
/// o se desactivan (no se borran, para conservar quién hizo cada venta).
/// </summary>
public partial class PaginaUsuarios : UserControl, IPagina
{
    private readonly ClienteApi _api;
    private readonly int _miId;

    /// <summary>El usuario que está en el formulario (null = uno nuevo).</summary>
    private UsuarioDto? _enFormulario;
    private bool _cargandoFormulario;
    private bool _sucio;
    private bool _ocupado;

    /// <param name="miId">El administrador que está usando la página (no puede desactivarse a sí mismo).</param>
    public PaginaUsuarios(ClienteApi api, int miId)
    {
        InitializeComponent();
        _api = api;
        _miId = miId;
        CrearCasillasPermisos();
        Loaded += async (_, _) => await CargarAsync();
    }

    // ───────────────────────────── IPagina ─────────────────────────────

    public bool ManejarTecla(KeyEventArgs e)
    {
        if (_ocupado)
            return true;

        switch (e.Key)
        {
            case Key.F2:
                if (ConfirmarDescartar())
                    NuevoUsuario();
                return true;

            // Enter guarda; si no se ha cambiado nada, lleva al formulario para empezar a escribir.
            case Key.Enter when !_sucio && _enFormulario is not null:
                Enfocar();
                return true;

            case Key.Enter:
                Lanzar(GuardarAsync);
                return true;

            // Esc con cambios sin guardar: los deshace. Sin cambios: vuelve a la caja (lo hace la ventana).
            case Key.Escape when _sucio:
                Deshacer();
                return true;

            // Supr elimina el usuario escogido (no mientras se escribe en el formulario).
            case Key.Delete when !Formulario.IsKeyboardFocusWithin:
                Lanzar(EliminarAsync);
                return true;

            // Las flechas mueven la lista, salvo dentro de las cajas de texto del formulario.
            case Key.Up or Key.Down when !Formulario.IsKeyboardFocusWithin:
                if (ListaUsuarios.Items.Count > 0)
                {
                    var nuevo = Math.Clamp(ListaUsuarios.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, ListaUsuarios.Items.Count - 1);
                    ListaUsuarios.SelectedIndex = nuevo;
                    ListaUsuarios.ScrollIntoView(ListaUsuarios.SelectedItem);
                }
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
    }

    public void Enfocar()
    {
        CajaNombre.Focus();
        CajaNombre.SelectAll();
    }

    // ───────────────────────────── Lista ─────────────────────────────

    private async Task CargarAsync(int? seleccionarId = null)
    {
        _ocupado = true;
        try
        {
            var filas = (await _api.ListarUsuariosAsync()).Select(u => new FilaUsuario(u, u.Id == _miId)).ToList();
            _cargandoFormulario = true; // al cambiar la lista no se pregunta por cambios (ya se guardaron)
            ListaUsuarios.ItemsSource = filas;
            var fila = filas.FirstOrDefault(f => f.Usuario.Id == (seleccionarId ?? _enFormulario?.Id))
                       ?? filas.FirstOrDefault(f => f.Usuario.Id == _miId) ?? filas.FirstOrDefault();
            ListaUsuarios.SelectedItem = fila;
            _cargandoFormulario = false;
            Llenar(fila?.Usuario);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo cargar la lista: " + ex.Message);
        }
        finally
        {
            _cargandoFormulario = false;
            _ocupado = false;
        }
    }

    private FilaUsuario? _seleccionAnterior;

    private void ListaUsuarios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cargandoFormulario)
        {
            _seleccionAnterior = ListaUsuarios.SelectedItem as FilaUsuario;
            return;
        }

        var fila = ListaUsuarios.SelectedItem as FilaUsuario;
        if (fila?.Usuario.Id == _enFormulario?.Id && _enFormulario is not null)
            return;

        if (!ConfirmarDescartar())
        {
            // Se queda en el que estaba editando.
            _cargandoFormulario = true;
            ListaUsuarios.SelectedItem = _seleccionAnterior;
            _cargandoFormulario = false;
            return;
        }

        _seleccionAnterior = fila;
        Llenar(fila?.Usuario);
    }

    /// <summary>La lista está dentro de un ScrollViewer: la rueda del mouse mueve ese, no la lista.</summary>
    private void ListaUsuarios_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
            return;
        e.Handled = true;
        var copia = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = sender };
        ((UIElement)((FrameworkElement)sender).Parent).RaiseEvent(copia);
    }

    // ───────────────────────────── Formulario ─────────────────────────────

    private void Nuevo_Click(object sender, RoutedEventArgs e)
    {
        if (!_ocupado && ConfirmarDescartar())
            NuevoUsuario();
    }

    /// <summary>
    /// Desactiva el usuario tal como está guardado (no con lo que haya escrito en el formulario, que pudo descartarse).
    /// </summary>
    private async Task DesactivarAsync(UsuarioDto usuario)
    {
        _ocupado = true;
        try
        {
            var datos = new GuardarUsuarioDto(usuario.Nombre, usuario.NombreUsuario, usuario.Rol, Activo: false,
                Clave: null, DebeCambiarClave: usuario.DebeCambiarClave, Permisos: usuario.Permisos);
            var guardado = await _api.GuardarUsuarioAsync(usuario.Id, datos);
            _sucio = false;
            _enFormulario = guardado;
            await CargarAsync(guardado.Id);
            MostrarInfo($"Se desactivó a {guardado.Nombre}: ya no puede entrar a la caja. Su historial se conserva.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
            MostrarError("No se pudo desactivar: " + ex.Message);
        }
        finally
        {
            _ocupado = false;
        }
    }

    private async void Eliminar_Click(object sender, RoutedEventArgs e) => await EliminarAsync();

    /// <summary>
    /// Elimina el usuario escogido si nunca ha trabajado (por ejemplo, creado por error). Si ya tiene ventas o turnos,
    /// el servidor no lo deja (se perdería el historial): se ofrece desactivarlo.
    /// </summary>
    private async Task EliminarAsync()
    {
        if (_ocupado || _enFormulario is not { } usuario)
            return;
        if (usuario.Id == _miId)
        {
            MostrarError("No puede eliminar su propio usuario.");
            return;
        }
        if (!ConfirmarDescartar())
            return;
        if (MessageBox.Show(Window.GetWindow(this)!,
                $"¿Eliminar a {usuario.Nombre} (@{usuario.NombreUsuario})?\n\nSolo se puede si nunca ha trabajado en la caja. Esto no se puede deshacer.",
                "Eliminar usuario", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        try
        {
            await _api.EliminarUsuarioAsync(usuario.Id);
            _sucio = false;
            _enFormulario = null;
            await CargarAsync();
            MostrarInfo($"Se eliminó el usuario {usuario.Nombre}.");
        }
        catch (ErrorApiException ex) when (ex.Titulo == Supermercado.Contratos.Problemas.UsuarioConHistorial)
        {
            _ocupado = false;
            if (!usuario.Activo)
            {
                MostrarError(ex.Message + " Ya está desactivado.");
                return;
            }
            if (MessageBox.Show(Window.GetWindow(this)!, ex.Message + "\n\n¿Desactivarlo ahora?", "No se puede eliminar",
                    MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) == MessageBoxResult.Yes)
                await DesactivarAsync(usuario);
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

    private async void Guardar_Click(object sender, RoutedEventArgs e) => await GuardarAsync();

    private void Cancelar_Click(object sender, RoutedEventArgs e) => Deshacer();

    private void CambiarClave_Click(object sender, RoutedEventArgs e)
    {
        PanelClaveActual.Visibility = Visibility.Collapsed;
        PanelClaveNueva.Visibility = Visibility.Visible;
        TextoClave.Text = "Contraseña nueva";
        CajaClave.Focus();
    }

    /// <summary>Una casilla por permiso, con su nombre y una explicación corta.</summary>
    private void CrearCasillasPermisos()
    {
        foreach (var (permiso, nombre, detalle) in Permisos.Todos)
        {
            var texto = new StackPanel();
            texto.Children.Add(new TextBlock { Text = nombre, FontSize = 15, FontWeight = FontWeights.SemiBold });
            texto.Children.Add(new TextBlock
            {
                Text = detalle, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("TextoSuave"),
            });
            var casilla = new CheckBox { Content = texto, Tag = permiso, Margin = new Thickness(0, 7, 0, 7), VerticalContentAlignment = VerticalAlignment.Top };
            casilla.Checked += Campo_Cambio;
            casilla.Unchecked += Campo_Cambio;
            ListaPermisos.Children.Add(casilla);
        }
    }

    private Permiso PermisosMarcados() => ListaPermisos.Children.OfType<CheckBox>()
        .Where(c => c.IsChecked == true)
        .Aggregate(Permiso.Ninguno, (todos, c) => todos | (Permiso)c.Tag);

    private void MarcarPermisos(Permiso permisos)
    {
        foreach (var casilla in ListaPermisos.Children.OfType<CheckBox>())
            casilla.IsChecked = (permisos & (Permiso)casilla.Tag) != 0;
    }

    /// <summary>Los permisos solo se muestran para un cajero (un administrador puede todo).</summary>
    private void MostrarPermisosSegunRol()
    {
        var esCajero = OpcionCajero.IsChecked == true;
        PanelPermisos.Visibility = esCajero ? Visibility.Visible : Visibility.Collapsed;
        TextoPermisosAdmin.Visibility = esCajero ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Campo_Cambio(object sender, RoutedEventArgs e)
    {
        if (sender == OpcionCajero || sender == OpcionAdministrador)
            MostrarPermisosSegunRol();
        if (!_cargandoFormulario)
            _sucio = true;
    }

    private void NuevoUsuario()
    {
        _cargandoFormulario = true;
        ListaUsuarios.SelectedItem = null;
        _cargandoFormulario = false;
        Llenar(null);
        Enfocar();
    }

    /// <summary>Deja el formulario como estaba al escoger el usuario (o vuelve al que estaba escogido).</summary>
    private void Deshacer()
    {
        _sucio = false;
        if (_enFormulario is null)
        {
            var fila = ListaUsuarios.Items.OfType<FilaUsuario>().FirstOrDefault(f => f.Usuario.Id == _miId)
                       ?? ListaUsuarios.Items.OfType<FilaUsuario>().FirstOrDefault();
            _cargandoFormulario = true;
            ListaUsuarios.SelectedItem = fila;
            _cargandoFormulario = false;
            Llenar(fila?.Usuario);
        }
        else
        {
            Llenar(_enFormulario);
        }
        MostrarInfo("Se deshicieron los cambios.");
    }

    /// <summary>Pone en el formulario el usuario escogido, o lo deja en blanco para uno nuevo.</summary>
    private void Llenar(UsuarioDto? usuario)
    {
        _cargandoFormulario = true;
        try
        {
            _enFormulario = usuario;
            ErrorNombre.Text = ErrorUsuario.Text = ErrorClave.Text = ErrorGeneral.Text = "";
            CajaClave.Password = CajaConfirmar.Password = "";

            var esYo = usuario?.Id == _miId;
            BloqueRol.IsEnabled = !esYo;
            BloqueEstado.IsEnabled = !esYo;
            BotonEliminar.IsEnabled = usuario is not null && !esYo;
            TextoNotaYo.Visibility = esYo ? Visibility.Visible : Visibility.Collapsed;

            if (usuario is null)
            {
                TextoTituloFormulario.Text = "NUEVO USUARIO";
                CajaNombre.Text = CajaUsuario.Text = "";
                OpcionCajero.IsChecked = true;
                OpcionActivo.IsChecked = true;
                MarcarPermisos(Permiso.DefinirBaseInicial);
                PanelEstado.Visibility = Visibility.Collapsed;
                PanelClaveActual.Visibility = Visibility.Collapsed;
                PanelClaveNueva.Visibility = Visibility.Visible;
                TextoClave.Text = $"Contraseña (cajero: mínimo {Claves.MinimoCajero}, puede ser un PIN · administrador: mínimo {Claves.MinimoAdministrador})";
            }
            else
            {
                TextoTituloFormulario.Text = "EDITAR USUARIO";
                CajaNombre.Text = usuario.Nombre;
                CajaUsuario.Text = usuario.NombreUsuario;
                (usuario.Rol == Rol.Administrador ? OpcionAdministrador : OpcionCajero).IsChecked = true;
                (usuario.Activo ? OpcionActivo : OpcionDesactivado).IsChecked = true;
                MarcarPermisos(usuario.Permisos);
                PanelEstado.Visibility = Visibility.Visible;
                PanelClaveActual.Visibility = Visibility.Visible;
                PanelClaveNueva.Visibility = Visibility.Collapsed;
                TextoClave.Text = "Contraseña";
            }
            MostrarPermisosSegunRol();
            _sucio = false;
        }
        finally
        {
            _cargandoFormulario = false;
        }
    }

    /// <summary>Si hay cambios sin guardar, pregunta si se pueden perder.</summary>
    private bool ConfirmarDescartar()
    {
        if (!_sucio)
            return true;
        var quien = _enFormulario is null ? "el usuario nuevo" : _enFormulario.Nombre;
        var descartar = MessageBox.Show(Window.GetWindow(this)!,
            $"Hay cambios sin guardar en {quien}. ¿Descartarlos?", "Cambios sin guardar",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (descartar)
            _sucio = false;
        return descartar;
    }

    private async Task GuardarAsync()
    {
        if (_ocupado)
            return;

        ErrorNombre.Text = ErrorUsuario.Text = ErrorClave.Text = ErrorGeneral.Text = "";
        var existente = _enFormulario;
        var rol = OpcionAdministrador.IsChecked == true ? Rol.Administrador : Rol.Cajero;
        var cambiaClave = PanelClaveNueva.Visibility == Visibility.Visible;
        var clave = !cambiaClave || CajaClave.Password.Length == 0 ? null : CajaClave.Password;
        var activo = existente is null || OpcionActivo.IsChecked == true;
        var datos = new GuardarUsuarioDto(CajaNombre.Text.Trim(), CajaUsuario.Text.Trim(), rol, activo, clave,
            false, rol == Rol.Cajero ? PermisosMarcados() : Permiso.Ninguno);

        var errores = datos.Validar(esNuevo: existente is null);
        if (!errores.ContainsKey(nameof(datos.Clave)) && clave is not null && clave != CajaConfirmar.Password)
            errores[nameof(datos.Clave)] = ["Las dos contraseñas no son iguales."];
        if (errores.Count > 0)
        {
            MostrarErrores(errores);
            return;
        }

        if (existente is { Activo: true } && !datos.Activo &&
            MessageBox.Show(Window.GetWindow(this)!, $"¿Desactivar a {existente.Nombre}? Ya no podrá entrar a la caja.",
                "Desactivar usuario", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        _ocupado = true;
        BotonGuardar.IsEnabled = false;
        try
        {
            var guardado = await _api.GuardarUsuarioAsync(existente?.Id, datos);
            _sucio = false;
            _enFormulario = guardado;
            await CargarAsync(guardado.Id);
            MostrarInfo(existente is null ? $"Se creó el usuario {guardado.Nombre} (@{guardado.NombreUsuario})."
                : $"Se guardaron los cambios de {guardado.Nombre}.");
        }
        catch (ErrorApiException ex)
        {
            if (ex.Errores.Count > 0)
                MostrarErrores(ex.Errores);
            else
                ErrorGeneral.Text = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ErrorGeneral.Text = "No se pudo conectar con el servidor. Intente de nuevo.";
        }
        finally
        {
            _ocupado = false;
            BotonGuardar.IsEnabled = true;
        }
    }

    private void MostrarErrores(IReadOnlyDictionary<string, string[]> errores)
    {
        foreach (var (campo, mensajes) in errores)
        {
            var texto = string.Join(" ", mensajes);
            switch (campo.ToLowerInvariant())
            {
                case "nombre": ErrorNombre.Text = texto; break;
                case "nombreusuario": ErrorUsuario.Text = texto; break;
                case "clave": ErrorClave.Text = texto; break;
                default: ErrorGeneral.Text = (ErrorGeneral.Text + "\n" + texto).Trim(); break;
            }
        }

        // Si falta la contraseña de un usuario existente, se abre el campo para escribirla.
        if (ErrorClave.Text.Length > 0 && PanelClaveNueva.Visibility != Visibility.Visible)
            CambiarClave_Click(this, new RoutedEventArgs());

        Control? primero = ErrorNombre.Text.Length > 0 ? CajaNombre
            : ErrorUsuario.Text.Length > 0 ? CajaUsuario
            : ErrorClave.Text.Length > 0 ? CajaClave : null;
        primero?.Focus();
        SystemSounds.Beep.Play();
    }

    // ───────────────────────────── Pantalla ─────────────────────────────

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

    public sealed record FilaUsuario(UsuarioDto Usuario, bool EsYo)
    {
        public string Nombre => Usuario.Nombre;
        public string Arroba => "@" + Usuario.NombreUsuario;
        public string Inicial => Usuario.Nombre.Trim() is { Length: > 0 } n ? n[..1].ToUpperInvariant() : "?";
        public bool EsAdministrador => Usuario.Rol == Supermercado.Contratos.Usuarios.Rol.Administrador;
        public string Rol => EsAdministrador ? "Administrador" : "Cajero";
        public bool Activo => Usuario.Activo;
        public string Estado => Usuario.Activo ? "Activo" : "Desactivado";

        public string Detalle => !Usuario.Activo ? "Desactivado: no puede entrar a la caja"
            : EsYo ? "Usted · sesión actual"
            : Usuario.DebeCambiarClave ? "Contraseña temporal: la cambia al entrar"
            : EsAdministrador ? "Puede hacer todo"
            : Usuario.Permisos == Permiso.Ninguno ? "Vende y cobra"
            : "Vende y cobra · " + string.Join(", ", Permisos.Todos.Where(p => Usuario.Permisos.HasFlag(p.Permiso)).Select(p => p.Nombre.ToLowerInvariant()));
    }
}
