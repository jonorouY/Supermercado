using Supermercado.Contratos.Licencias;
using Supermercado.Licencias;

namespace Supermercado.Api.Licenciamiento;

/// <summary>
/// Lee el archivo de licencia del servidor y responde qué módulos están activos.
/// Se revisa de nuevo cada hora, así una licencia que vence se detecta sin reiniciar,
/// y una licencia nueva se toma con solo copiar el archivo.
/// </summary>
public sealed class ServicioLicencia(IConfiguration configuracion, IHostEnvironment entorno, ILogger<ServicioLicencia> log, TimeProvider reloj)
{
    private static readonly TimeSpan IntervaloRevision = TimeSpan.FromHours(1);

    private readonly Lock _candado = new();
    private ResultadoLicencia? _actual;
    private DateTimeOffset _revisadaEl;

    public ResultadoLicencia Actual
    {
        get
        {
            lock (_candado)
            {
                if (_actual is null || reloj.GetUtcNow() - _revisadaEl > IntervaloRevision)
                {
                    _actual = Cargar();
                    _revisadaEl = reloj.GetUtcNow();
                }
                return _actual;
            }
        }
    }

    public bool Permite(Modulo modulo) => Actual.Permite(modulo);

    private ResultadoLicencia Cargar()
    {
        var ruta = configuracion["Licencia:Archivo"] ?? "licencia.lic";
        if (!Path.IsPathRooted(ruta))
            ruta = Path.Combine(entorno.ContentRootPath, ruta);

        ResultadoLicencia resultado;
        if (!File.Exists(ruta))
        {
            resultado = ResultadoLicencia.Invalida($"No se encontró el archivo de licencia ({ruta}). Funcionando con los módulos básicos.");
        }
        else
        {
            var hoy = DateOnly.FromDateTime(reloj.GetLocalNow().Date);
            resultado = FirmaLicencias.Verificar(File.ReadAllText(ruta), ClavePublica.Valor, hoy);
        }

        if (resultado.Valida)
            log.LogInformation("Licencia: {Mensaje}", resultado.Mensaje);
        else
            log.LogWarning("Licencia: {Mensaje}", resultado.Mensaje);

        return resultado;
    }
}
