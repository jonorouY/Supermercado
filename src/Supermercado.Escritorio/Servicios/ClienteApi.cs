using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Supermercado.Contratos;
using Supermercado.Contratos.Clientes;
using Supermercado.Contratos.Licencias;
using Supermercado.Contratos.Proveedores;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Reportes;
using Supermercado.Contratos.Respaldos;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Usuarios;
using Supermercado.Contratos.Ventas;

namespace Supermercado.Escritorio.Servicios;

/// <summary>
/// Habla con el servidor (la API) por la red. La caja NUNCA se conecta directo a la base de datos:
/// todo pasa por aquí. Así el día de mañana el servidor puede estar en la nube sin cambiar la caja.
/// </summary>
public sealed class ClienteApi : IDisposable
{
    private readonly HttpClient _http;

    public ClienteApi(ConfiguracionCliente configuracion)
    {
        _http = new HttpClient(new MensajeConexionClaro { InnerHandler = new HttpClientHandler() })
        {
            BaseAddress = new Uri(configuracion.ServidorUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    public Uri Servidor => _http.BaseAddress!;

    /// <summary>
    /// Código de la sesión del usuario que ingresó. Se envía en cada petición para que el servidor
    /// sepa quién es y qué puede hacer.
    /// </summary>
    public bool TieneSesion => _http.DefaultRequestHeaders.Authorization is not null;

    /// <summary>Token de la sesión actual (para que un administrador autorice algo en la venta del cajero).</summary>
    public string? Token => _http.DefaultRequestHeaders.Authorization?.Parameter;

    private void PonerToken(string? token) =>
        _http.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);

    // ───────────────────────────── Sesión ─────────────────────────────

    /// <summary>¿Ya hay usuarios, o hay que crear el primer administrador?</summary>
    public async Task<EstadoSesionDto> EstadoSesionAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<EstadoSesionDto>(Relativa(Rutas.Sesion) + "/estado", ct)
        ?? throw new ErrorApiException(HttpStatusCode.OK, "El servidor no respondió el estado.");

    public Task<SesionDto> CrearAdministradorInicialAsync(CrearAdministradorInicialDto datos, CancellationToken ct = default) =>
        EnviarSesionAsync(Relativa(Rutas.Sesion) + "/administrador-inicial", datos, ct);

    /// <summary>Ingresa con usuario y contraseña. Si sale bien, las siguientes peticiones van a nombre de ese usuario.</summary>
    public Task<SesionDto> IniciarSesionAsync(IniciarSesionDto datos, CancellationToken ct = default) =>
        EnviarSesionAsync(Relativa(Rutas.Sesion), datos, ct);

    private async Task<SesionDto> EnviarSesionAsync<T>(string url, T datos, CancellationToken ct)
    {
        PonerToken(null);
        using var respuesta = await _http.PostAsJsonAsync(url, datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        var sesion = await respuesta.Content.ReadFromJsonAsync<SesionDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la sesión.");
        PonerToken(sesion.Token);
        return sesion;
    }

    /// <summary>Sale de la sesión. Si falla la red no importa: la sesión vence sola.</summary>
    public async Task CerrarSesionAsync()
    {
        if (!TieneSesion)
            return;
        try
        {
            using var respuesta = await _http.DeleteAsync(Relativa(Rutas.Sesion));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
        }
        PonerToken(null);
    }

    /// <summary>El usuario de la sesión, al día (por ejemplo, si un administrador le cambió los permisos).</summary>
    public async Task<UsuarioDto> UsuarioActualAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Sesion), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<UsuarioDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el usuario.");
    }

    public async Task<UsuarioDto> CambiarClaveAsync(CambiarClaveDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.Sesion) + "/cambiar-clave", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<UsuarioDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el usuario.");
    }

    // ───────────────────────────── Usuarios (administrador) ─────────────────────────────

    public async Task<IReadOnlyList<UsuarioDto>> ListarUsuariosAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Usuarios), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<UsuarioDto>>(ct) ?? [];
    }

    public async Task<UsuarioDto> GuardarUsuarioAsync(int? id, GuardarUsuarioDto datos, CancellationToken ct = default)
    {
        using var respuesta = id is null
            ? await _http.PostAsJsonAsync(Relativa(Rutas.Usuarios), datos, ct)
            : await _http.PutAsJsonAsync($"{Relativa(Rutas.Usuarios)}/{id}", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<UsuarioDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el usuario.");
    }

    /// <summary>Elimina un usuario sin historial. Si ya trabajó, el servidor responde 409 (<see cref="Problemas.UsuarioConHistorial"/>).</summary>
    public async Task EliminarUsuarioAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.Usuarios)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return; // ya no estaba
        await AsegurarExitoAsync(respuesta, ct);
    }

    // ───────────────────────────── Turnos de caja ─────────────────────────────

    public async Task<TurnoActualDto> TurnoActualAsync(int numeroCaja, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Turnos)}/actual?numeroCaja={numeroCaja}", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<TurnoActualDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el turno.");
    }

    public async Task<TurnoDto> AbrirTurnoAsync(AbrirTurnoDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.Turnos), datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<TurnoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el turno.");
    }

    public async Task<TurnoDto> GuardarObservacionCierreAsync(long id, ObservacionCierreDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Turnos)}/{id}/observaciones", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<TurnoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el cierre.");
    }

    public async Task<TurnoDto> CerrarTurnoAsync(long id, CerrarTurnoDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Turnos)}/{id}/cerrar", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<TurnoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el cierre.");
    }

    // ───────────────────────────── Datos del negocio (tiquete) ─────────────────────────────

    public async Task<DatosNegocioDto> ObtenerNegocioAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Negocio), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<DatosNegocioDto>(ct) ?? DatosNegocioDto.Vacio;
    }

    public async Task<DatosNegocioDto> GuardarNegocioAsync(DatosNegocioDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PutAsJsonAsync(Relativa(Rutas.Negocio), datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<DatosNegocioDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió los datos del negocio.");
    }

    // ───────────────────────────── Retiros, gastos e ingresos ─────────────────────────────

    public async Task<IReadOnlyList<MovimientoCajaDto>> MovimientosCajaAsync(long turnoId, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Turnos)}/{turnoId}/movimientos", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<MovimientoCajaDto>>(ct) ?? [];
    }

    /// <summary>Registra un retiro, gasto o ingreso (solo administrador).</summary>
    public async Task<MovimientoCajaDto> RegistrarMovimientoCajaAsync(long turnoId, RegistrarMovimientoCajaDto datos,
        CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Turnos)}/{turnoId}/movimientos", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<MovimientoCajaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el movimiento.");
    }

    // ───────────────────────────── Reportes (administrador) ─────────────────────────────

    /// <summary>Reporte de ventas. Con meses de datos puede tardar, por eso usa un límite de tiempo más largo.</summary>
    public async Task<ReporteVentasDto> ReporteVentasAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        using var largo = new HttpClient { BaseAddress = _http.BaseAddress, Timeout = TimeSpan.FromMinutes(2) };
        largo.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;
        using var respuesta = await largo.GetAsync($"{Relativa(Rutas.Reportes)}/ventas?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ReporteVentasDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el reporte.");
    }

    public async Task<IReadOnlyList<CierreResumenDto>> ReporteCierresAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Reportes)}/cierres?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<CierreResumenDto>>(ct) ?? [];
    }

    // ───────────────────────────── Copias de seguridad (administrador) ─────────────────────────────

    public async Task<EstadoRespaldosDto> EstadoRespaldosAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Respaldos), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<EstadoRespaldosDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el estado de las copias.");
    }

    public async Task<EstadoRespaldosDto> GuardarConfiguracionRespaldosAsync(ConfiguracionRespaldosDto datos,
        CancellationToken ct = default)
    {
        using var respuesta = await _http.PutAsJsonAsync(Relativa(Rutas.Respaldos) + "/configuracion", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<EstadoRespaldosDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el estado de las copias.");
    }

    /// <summary>Saca una copia ahora. Puede tardar minutos con una base grande, por eso no usa el límite normal de 10 s.</summary>
    public async Task<ResultadoRespaldoDto> HacerRespaldoAsync(CancellationToken ct = default)
    {
        using var largo = new HttpClient { BaseAddress = _http.BaseAddress, Timeout = TimeSpan.FromMinutes(20) };
        largo.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;
        using var respuesta = await largo.PostAsync(Relativa(Rutas.Respaldos), null, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ResultadoRespaldoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el resultado de la copia.");
    }

    /// <summary>Vuelve la base de datos a una copia (antes el servidor guarda una de cómo está ahora). Puede tardar minutos.</summary>
    public async Task<ResultadoRespaldoDto> RestaurarCopiaAsync(string nombre, CancellationToken ct = default)
    {
        using var largo = new HttpClient { BaseAddress = _http.BaseAddress, Timeout = TimeSpan.FromMinutes(40) };
        largo.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;
        using var respuesta = await largo.PostAsJsonAsync(Relativa(Rutas.Respaldos) + "/restaurar", new RestaurarCopiaDto(nombre), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ResultadoRespaldoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el resultado de la restauración.");
    }

    public async Task<bool> ServidorDisponibleAsync(CancellationToken ct = default)
    {
        try
        {
            using var respuesta = await _http.GetAsync(Relativa(Rutas.Salud), ct);
            return respuesta.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    public Task<EstadoLicenciaDto?> ObtenerLicenciaAsync(CancellationToken ct = default) =>
        _http.GetFromJsonAsync<EstadoLicenciaDto>(Relativa(Rutas.Licencia), ct);

    public async Task<string> ObtenerEquipoLicenciaAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Licencia) + "/equipo", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return (await respuesta.Content.ReadFromJsonAsync<EquipoLicenciaDto>(ct))!.IdEquipo;
    }

    public async Task<EstadoLicenciaDto> ImportarLicenciaLocalAsync(string contenido, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(
            Relativa(Rutas.Licencia) + "/local", new ArchivoLicenciaDto(contenido), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return (await respuesta.Content.ReadFromJsonAsync<EstadoLicenciaDto>(ct))!;
    }

    /// <summary>Máximo de productos que trae una búsqueda. Para ver otros, se escribe parte del nombre o código.</summary>
    public const int MaximoProductosPorBusqueda = 200;

    /// <param name="soloStockBajo">Solo los que llegaron a su mínimo (hay que pedir), del más urgente al menos.</param>
    /// <param name="categoriaId">Solo los de esa categoría; 0 = los que no tienen categoría; null = todos.</param>
    public async Task<IReadOnlyList<ProductoDto>> ListarProductosAsync(string? buscar, bool incluirInactivos = false,
        bool soloStockBajo = false, int? categoriaId = null, CancellationToken ct = default, bool soloGranel = false, bool detallePedido = false)
    {
        var url = Relativa(Rutas.Productos) + $"?tamano={MaximoProductosPorBusqueda}";
        if (categoriaId is not null)
            url += $"&categoriaId={categoriaId}";
        if (incluirInactivos)
            url += "&incluirInactivos=true";
        if (soloStockBajo)
            url += "&stockBajo=true";
        if (soloStockBajo && detallePedido)
            url += "&detallePedido=true";
        if (soloGranel)
            url += "&granel=true";
        if (!string.IsNullOrWhiteSpace(buscar))
            url += "&buscar=" + Uri.EscapeDataString(buscar.Trim());

        using var respuesta = await _http.GetAsync(url, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<ProductoDto>>(ct) ?? [];
    }

    /// <summary>Todos los productos activos (de a 500 por página), para exportarlos a Excel.</summary>
    public async Task<IReadOnlyList<ProductoDto>> ListarTodosLosProductosAsync(CancellationToken ct = default)
    {
        const int tamano = 500;
        var todos = new List<ProductoDto>();
        for (var pagina = 1; ; pagina++)
        {
            using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Productos)}?tamano={tamano}&pagina={pagina}", ct);
            await AsegurarExitoAsync(respuesta, ct);
            var lote = await respuesta.Content.ReadFromJsonAsync<List<ProductoDto>>(ct) ?? [];
            todos.AddRange(lote);
            if (lote.Count < tamano)
                return todos;
        }
    }

    /// <summary>Busca un producto por código de barras. Devuelve null si no existe.</summary>
    public async Task<ProductoDto?> ObtenerPorCodigoAsync(string codigoBarras, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Productos) + "/codigo/" + Uri.EscapeDataString(codigoBarras.Trim());
        using var respuesta = await _http.GetAsync(url, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    /// <summary>Producto con ese código de balanza (PLU), para las etiquetas de peso. Null si ninguno lo tiene.</summary>
    public async Task<ProductoDto?> ObtenerPorCodigoBalanzaAsync(string codigo, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Productos) + "/balanza/" + Uri.EscapeDataString(codigo.Trim());
        using var respuesta = await _http.GetAsync(url, ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    public async Task<ProductoDto?> ObtenerProductoAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Productos)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct);
    }

    public async Task<IReadOnlyList<ProveedorOpcionDto>> ProveedoresParaProductoAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync<List<ProveedorOpcionDto>>($"{Relativa(Rutas.Productos)}/proveedores", ct) ?? [];

    /// <summary>Crea un producto. Si el servidor lo rechaza (código repetido...) lanza <see cref="ErrorApiException"/>.</summary>
    public async Task<ProductoDto> CrearProductoAsync(GuardarProductoDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.Productos), datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el producto.");
    }

    /// <summary>Modifica un producto (también sirve para volver a activarlo).</summary>
    public async Task<ProductoDto> ActualizarProductoAsync(int id, GuardarProductoDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PutAsJsonAsync($"{Relativa(Rutas.Productos)}/{id}", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el producto.");
    }

    /// <summary>Desactiva un producto: deja de venderse, pero no se borra (se conserva el historial).</summary>
    public async Task DesactivarProductoAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.Productos)}/{id}", ct);
        await AsegurarExitoAsync(respuesta, ct);
    }

    /// <summary>Borra el producto (solo si nunca se ha vendido; si no, 409 <see cref="Problemas.ProductoConVentas"/>).</summary>
    public async Task EliminarProductoAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.Productos)}/{id}/definitivo", ct);
        await AsegurarExitoAsync(respuesta, ct);
    }

    /// <summary>
    /// Suma o resta inventario (llegó mercancía, conteo, daño...). Devuelve el producto con el stock nuevo.
    /// </summary>
    public async Task<ProductoDto> AjustarStockAsync(int id, AjusteStockDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Productos)}/{id}/ajustes-stock", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el producto.");
    }

    /// <summary>Importar productos desde Excel (con SoloRevisar: vista previa). Miles de filas pueden tardar.</summary>
    public async Task<ResultadoImportacionDto> ImportarProductosAsync(ImportarProductosDto datos, CancellationToken ct = default)
    {
        using var largo = new HttpClient { BaseAddress = _http.BaseAddress, Timeout = TimeSpan.FromMinutes(5) };
        largo.DefaultRequestHeaders.Authorization = _http.DefaultRequestHeaders.Authorization;
        using var respuesta = await largo.PostAsJsonAsync($"{Relativa(Rutas.Productos)}/importar", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ResultadoImportacionDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el resultado.");
    }

    /// <summary>Historial de inventario de un producto, del más reciente al más antiguo.</summary>
    public async Task<IReadOnlyList<MovimientoInventarioDto>> MovimientosAsync(int id, int limite = 200,
        CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Productos)}/{id}/movimientos?limite={limite}", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<MovimientoInventarioDto>>(ct) ?? [];
    }

    /// <summary>
    /// Envía la venta al servidor. Si el servidor la rechaza (precio cambió, falta dinero...)
    /// lanza <see cref="ErrorApiException"/> con el mensaje para mostrar al cajero.
    /// </summary>
    public async Task<VentaDto> RegistrarVentaAsync(RegistrarVentaDto venta, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.Ventas), venta, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<VentaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la venta.");
    }

    /// <summary>Ventas de un turno, de la más reciente a la más antigua.</summary>
    public async Task<IReadOnlyList<VentaResumenDto>> VentasDelTurnoAsync(long turnoId, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Ventas)}?turnoId={turnoId}", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<VentaResumenDto>>(ct) ?? [];
    }

    public async Task<VentaDto?> ObtenerVentaAsync(long id, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Ventas)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<VentaDto>(ct);
    }

    /// <summary>Anula una venta (solo administrador): deja de contar en el cierre y el inventario se devuelve.</summary>
    public async Task<VentaDto> AnularVentaAsync(long id, string motivo, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Ventas)}/{id}/anular", new AnularVentaDto(motivo), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<VentaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la venta.");
    }

    // ───────────────────────────── Clientes ─────────────────────────────

    /// <summary>
    /// Clientes que coinciden por nombre o documento (sin búsqueda: los más recientes), con lo que debe cada uno.
    /// Con <paramref name="conDeuda"/>, solo los que deben (los que más deben primero).
    /// </summary>
    public async Task<IReadOnlyList<ClienteDto>> BuscarClientesAsync(string? buscar, bool conDeuda = false, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Clientes) + "?conDeuda=" + (conDeuda ? "true" : "false") +
                  (string.IsNullOrWhiteSpace(buscar) ? "" : "&buscar=" + Uri.EscapeDataString(buscar.Trim()));
        using var respuesta = await _http.GetAsync(url, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<ClienteDto>>(ct) ?? [];
    }

    /// <summary>Un cliente por su id; null si ya no existe.</summary>
    public async Task<ClienteDto?> ObtenerClienteAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Clientes)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ClienteDto>(ct);
    }

    /// <summary>Crea (id null) o modifica un cliente.</summary>
    public async Task<ClienteDto> GuardarClienteAsync(int? id, GuardarClienteDto datos, CancellationToken ct = default)
    {
        using var respuesta = id is null
            ? await _http.PostAsJsonAsync(Relativa(Rutas.Clientes), datos, ct)
            : await _http.PutAsJsonAsync($"{Relativa(Rutas.Clientes)}/{id}", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ClienteDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el cliente.");
    }

    /// <summary>Lo que debe un cliente, su cupo y sus fiados y abonos.</summary>
    public async Task<EstadoCreditoDto> EstadoCreditoAsync(int clienteId, CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync($"{Relativa(Rutas.Clientes)}/{clienteId}/credito", ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<EstadoCreditoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la cuenta del cliente.");
    }

    /// <summary>Registra un abono del cliente en el turno abierto. Devuelve la cuenta ya actualizada.</summary>
    public async Task<EstadoCreditoDto> RegistrarAbonoAsync(int clienteId, RegistrarAbonoDto abono, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync($"{Relativa(Rutas.Clientes)}/{clienteId}/abonos", abono, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<EstadoCreditoDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la cuenta del cliente.");
    }

    /// <summary>Elimina un cliente sin ventas. Solo administrador.</summary>
    public async Task EliminarClienteAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.Clientes)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return;
        await AsegurarExitoAsync(respuesta, ct);
    }

    // ───────────────────────────── Proveedores (administrador) ─────────────────────────────

    public async Task<IReadOnlyList<ProveedorDto>> ListarProveedoresAsync(string? buscar = null, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.Proveedores) + (string.IsNullOrWhiteSpace(buscar) ? "" : "?buscar=" + Uri.EscapeDataString(buscar.Trim()));
        using var respuesta = await _http.GetAsync(url, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<ProveedorDto>>(ct) ?? [];
    }

    public async Task<ProveedorDto> GuardarProveedorAsync(int? id, GuardarProveedorDto datos, CancellationToken ct = default)
    {
        using var respuesta = id is null
            ? await _http.PostAsJsonAsync(Relativa(Rutas.Proveedores), datos, ct)
            : await _http.PutAsJsonAsync($"{Relativa(Rutas.Proveedores)}/{id}", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<ProveedorDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió el proveedor.");
    }

    public async Task EliminarProveedorAsync(int id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.Proveedores)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return;
        await AsegurarExitoAsync(respuesta, ct);
    }

    // ───────────────────────────── Categorías ─────────────────────────────

    public async Task<IReadOnlyList<CategoriaDto>> ListarCategoriasAsync(CancellationToken ct = default)
    {
        using var respuesta = await _http.GetAsync(Relativa(Rutas.Categorias), ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<CategoriaDto>>(ct) ?? [];
    }

    /// <summary>Crea (id null) o renombra una categoría. Solo administrador.</summary>
    public async Task<CategoriaDto> GuardarCategoriaAsync(int? id, string nombre, CancellationToken ct = default)
    {
        var datos = new GuardarCategoriaDto(nombre);
        using var respuesta = id is null
            ? await _http.PostAsJsonAsync(Relativa(Rutas.Categorias), datos, ct)
            : await _http.PutAsJsonAsync($"{Relativa(Rutas.Categorias)}/{id}", datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<CategoriaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la categoría.");
    }

    /// <summary>
    /// Elimina una categoría. Sus productos pasan a <paramref name="pasarA"/> o, si es null, quedan sin categoría.
    /// Solo administrador.
    /// </summary>
    public async Task EliminarCategoriaAsync(int id, int? pasarA = null, CancellationToken ct = default)
    {
        var ruta = $"{Relativa(Rutas.Categorias)}/{id}" + (pasarA is { } destino ? $"?pasarA={destino}" : "");
        using var respuesta = await _http.DeleteAsync(ruta, ct);

        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return; // ya no estaba
        await AsegurarExitoAsync(respuesta, ct);
    }

    // ───────────────────────────── Ventas en espera ─────────────────────────────

    /// <summary>Ventas en espera (todas, o solo las de una caja), de la más antigua a la más reciente.</summary>
    public async Task<IReadOnlyList<VentaEnEsperaDto>> VentasEnEsperaAsync(int? numeroCaja = null, CancellationToken ct = default)
    {
        var url = Relativa(Rutas.VentasEnEspera) + (numeroCaja is null ? "" : $"?numeroCaja={numeroCaja}");
        using var respuesta = await _http.GetAsync(url, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<List<VentaEnEsperaDto>>(ct) ?? [];
    }

    public async Task<VentaEnEsperaDto> PonerEnEsperaAsync(GuardarVentaEnEsperaDto datos, CancellationToken ct = default)
    {
        using var respuesta = await _http.PostAsJsonAsync(Relativa(Rutas.VentasEnEspera), datos, ct);
        await AsegurarExitoAsync(respuesta, ct);
        return await respuesta.Content.ReadFromJsonAsync<VentaEnEsperaDto>(ct)
            ?? throw new ErrorApiException(respuesta.StatusCode, "El servidor no devolvió la venta en espera.");
    }

    /// <summary>
    /// Borra una venta en espera (al retomarla o descartarla). Devuelve false si ya no existía,
    /// es decir, si otra caja la tomó primero.
    /// </summary>
    public async Task<bool> QuitarDeEsperaAsync(long id, CancellationToken ct = default)
    {
        using var respuesta = await _http.DeleteAsync($"{Relativa(Rutas.VentasEnEspera)}/{id}", ct);
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return false;
        await AsegurarExitoAsync(respuesta, ct);
        return true;
    }

    /// <summary>Si la respuesta es un error, lo convierte en un mensaje entendible.</summary>
    private static async Task AsegurarExitoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        if (respuesta.IsSuccessStatusCode)
            return;

        string mensaje;
        string? tituloProblema = null;
        var erroresPorCampo = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));
            var raiz = json.RootElement;
            var partes = new List<string>();
            if (raiz.TryGetProperty("errors", out var errores) && errores.ValueKind == JsonValueKind.Object)
            {
                foreach (var campo in errores.EnumerateObject())
                {
                    var textos = campo.Value.EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
                    erroresPorCampo[campo.Name] = textos;
                    partes.AddRange(textos);
                }
            }
            else
            {
                var tieneDetalle = raiz.TryGetProperty("detail", out var detalle);
                if (raiz.TryGetProperty("title", out var titulo))
                {
                    tituloProblema = titulo.GetString();
                    // Los títulos genéricos en inglés ("Unauthorized", "Forbidden") no se muestran.
                    if (tieneDetalle) partes.Add(tituloProblema ?? "");
                }
                if (tieneDetalle) partes.Add(detalle.GetString() ?? "");
            }
            mensaje = string.Join("\n", partes.Where(p => p.Length > 0));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            mensaje = "";
        }

        if (mensaje.Length == 0)
            mensaje = respuesta.StatusCode switch
            {
                HttpStatusCode.NotFound => "No se encontró en el servidor (quizás otra caja lo cambió). Actualice la lista.",
                HttpStatusCode.Unauthorized => "Su sesión se cerró o venció. Presione F7 para ingresar de nuevo.",
                HttpStatusCode.Forbidden => "Su usuario no tiene permiso para hacer esto.",
                _ => $"El servidor respondió con error {(int)respuesta.StatusCode} ({respuesta.ReasonPhrase}).",
            };

        throw new ErrorApiException(respuesta.StatusCode, mensaje, erroresPorCampo, tituloProblema);
    }

    // Las rutas empiezan con "/"; se la quitamos para que respeten la dirección base.
    private static string Relativa(string ruta) => ruta.TrimStart('/');

    public void Dispose() => _http.Dispose();
}

/// <summary>El servidor respondió, pero rechazó lo que se le pidió. El mensaje se puede mostrar al cajero.</summary>
public sealed class ErrorApiException(HttpStatusCode estado, string mensaje,
    IReadOnlyDictionary<string, string[]>? errores = null, string? titulo = null) : Exception(mensaje)
{
    public HttpStatusCode Estado { get; } = estado;

    /// <summary>Título del error que puso el servidor (ver <see cref="Contratos.Problemas"/>).</summary>
    public string? Titulo { get; } = titulo;

    /// <summary>Errores por campo (por ejemplo "CodigoBarras" → "Ya existe un producto con ese código").</summary>
    public IReadOnlyDictionary<string, string[]> Errores { get; } = errores ?? new Dictionary<string, string[]>();
}

/// <summary>
/// Cuando el servidor no responde, Windows da un mensaje técnico ("No se puede establecer una conexión ya que el
/// equipo de destino denegó expresamente dicha conexión. (localhost:5080)"). Este paso lo cambia por uno que el
/// cajero entienda. Sigue siendo un HttpRequestException, así que todo lo demás lo maneja igual.
/// </summary>
internal sealed class MensajeConexionClaro : DelegatingHandler
{
    public const string Mensaje = "No hay conexión con el servidor. Revise que el PC principal esté encendido y conectado a la red.";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            throw new HttpRequestException(Mensaje, ex);
        }
    }
}
