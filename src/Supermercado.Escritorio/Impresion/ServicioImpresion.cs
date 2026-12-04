using System.Net.Http;
using Supermercado.Contratos.Negocio;
using Supermercado.Contratos.Productos;
using Supermercado.Contratos.Tiquetes;
using Supermercado.Contratos.Turnos;
using Supermercado.Contratos.Ventas;
using Supermercado.Escritorio.Servicios;

namespace Supermercado.Escritorio.Impresion;

/// <summary>
/// Imprime tiquetes de venta, cierres de caja y pruebas en la impresora de esta caja, y abre el cajón.
/// La impresión corre aparte para que la caja no se congele si la impresora tarda.
/// </summary>
public sealed class ServicioImpresion(ClienteApi api)
{
    private DatosNegocioDto? _negocio;

    public ConfiguracionImpresora Configuracion { get; private set; } = ConfiguracionImpresora.Cargar();

    public void Recargar() => Configuracion = ConfiguracionImpresora.Cargar();

    /// <summary>Datos del negocio para el encabezado. Si no hay conexión, usa los últimos que trajo.</summary>
    public async Task<DatosNegocioDto> NegocioAsync()
    {
        try
        {
            _negocio = await api.ObtenerNegocioAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ErrorApiException)
        {
        }
        return _negocio ?? DatosNegocioDto.Vacio;
    }

    /// <summary>Para que el siguiente tiquete salga con los datos recién guardados.</summary>
    public void OlvidarNegocio() => _negocio = null;

    public async Task ImprimirVentaAsync(VentaDto venta, string? cajero, bool abrirCajon)
    {
        var config = Configuracion;
        var lineas = DisenoTiquete.Venta(await NegocioAsync(), venta, cajero, config.Columnas);
        await EnviarAsync(config, EscPos.Tiquete(lineas, config, abrirCajon && config.AbrirCajon), $"Venta {venta.Id}");
    }

    public async Task ImprimirCierreAsync(TurnoDto turno)
    {
        var config = Configuracion;
        var lineas = DisenoTiquete.Cierre(await NegocioAsync(), turno, config.Columnas);
        await EnviarAsync(config, EscPos.Tiquete(lineas, config, abrirCajon: false), $"Cierre turno {turno.Id}");
    }

    /// <summary>Comprobante de retiro, gasto o ingreso. Abre el cajón si así está configurado (sale o entra dinero).</summary>
    public async Task ImprimirMovimientoCajaAsync(MovimientoCajaDto movimiento, int numeroCaja, string cajero, bool imprimir)
    {
        var config = Configuracion;
        if (!imprimir)
        {
            if (config.AbrirCajon)
                await AbrirCajonAsync(config);
            return;
        }

        var lineas = DisenoTiquete.MovimientoCaja(await NegocioAsync(), movimiento, numeroCaja, cajero, config.Columnas);
        await EnviarAsync(config, EscPos.Tiquete(lineas, config, config.AbrirCajon), $"{movimiento.Tipo.Nombre()} {movimiento.Id}");
    }

    public Task AbrirCajonAsync(ConfiguracionImpresora? config = null) =>
        EnviarAsync(config ?? Configuracion, EscPos.SoloCajon(), "Abrir cajón");

    public Task ImprimirListaPedidoAsync(IReadOnlyList<(ProductoDto Producto, decimal Cantidad)> pedido)
    {
        var config = Configuracion;
        var lineas = new List<LineaTiquete> { new("Lista de pedido", Alineacion.Centro, Negrita: true) };
        foreach (var (producto, cantidad) in pedido)
        {
            lineas.AddRange(DisenoTiquete.Envolver(producto.Nombre, config.Columnas).Select(texto => new LineaTiquete(texto)));
            var unidades = cantidad.ToString("#,0.###", System.Globalization.CultureInfo.GetCultureInfo("es-CO"));
            lineas.Add(new LineaTiquete(DisenoTiquete.DosColumnas(producto.CodigoBarras, "+" + unidades, config.Columnas)));
            if (producto.Proveedor is { } proveedor)
                lineas.AddRange(DisenoTiquete.Envolver(proveedor, config.Columnas).Select(texto => new LineaTiquete(texto)));
        }
        return EnviarAsync(config, EscPos.Tiquete(lineas, config, abrirCajon: false), "Lista de pedido");
    }

    /// <summary>Imprime una prueba con una configuración que todavía no se ha guardado.</summary>
    public Task ImprimirPruebaAsync(ConfiguracionImpresora config, DatosNegocioDto negocio)
    {
        var lineas = DisenoTiquete.Prueba(negocio, config.NombreImpresora ?? "", config.Columnas);
        return EnviarAsync(config, EscPos.Tiquete(lineas, config, abrirCajon: false), "Prueba de impresión");
    }

    private static Task EnviarAsync(ConfiguracionImpresora config, byte[] datos, string documento)
    {
        if (!config.HayImpresora)
            throw new InvalidOperationException("Esta caja no tiene impresora configurada (F10 → Impresora).");
        return Task.Run(() => ImpresoraRaw.Enviar(config.NombreImpresora!, datos, "Afin POS - " + documento));
    }
}
