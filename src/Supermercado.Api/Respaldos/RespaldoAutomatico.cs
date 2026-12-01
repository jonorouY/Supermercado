namespace Supermercado.Api.Respaldos;

/// <summary>
/// Saca la copia de seguridad todos los días a la hora configurada. Al arrancar el servidor, si la
/// última copia tiene más de un día (por ejemplo, el PC estaba apagado a esa hora), saca una enseguida.
/// </summary>
public sealed class RespaldoAutomatico(ServicioRespaldo respaldo, TimeProvider reloj, ILogger<RespaldoAutomatico> log)
    : BackgroundService
{
    private static readonly TimeSpan EsperaAlArrancar = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Reintento = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!respaldo.Opciones.Automatico)
            return;

        try
        {
            // Se deja arrancar tranquilo al servidor antes de la primera copia.
            await Task.Delay(EsperaAlArrancar, reloj, ct);

            var ultima = respaldo.ListarCopias().FirstOrDefault();
            if (ultima is null || reloj.GetUtcNow() - ultima.FechaHora > TimeSpan.FromHours(24))
                await HacerAsync("al arrancar, la última copia tenía más de un día", ct);

            while (!ct.IsCancellationRequested)
            {
                var ahoraLocal = TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), reloj.LocalTimeZone).DateTime;
                var proxima = ServicioRespaldo.ProximaCopia(ahoraLocal, respaldo.Opciones.Hora);
                log.LogInformation("Próxima copia de seguridad automática: {Proxima:dd/MM/yyyy HH:mm}", proxima);

                // Si el administrador cambia la hora en F10, se deja de esperar y se calcula de nuevo.
                using var cambio = CancellationTokenSource.CreateLinkedTokenSource(ct);
                void Cancelar() => cambio.Cancel();
                respaldo.ConfiguracionCambiada += Cancelar;
                try
                {
                    await Task.Delay(proxima - ahoraLocal, reloj, cambio.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    continue;
                }
                finally
                {
                    respaldo.ConfiguracionCambiada -= Cancelar;
                }

                var resultado = await HacerAsync("copia diaria", ct);
                if (!resultado)
                {
                    // Si falló (USB desconectada no cuenta: eso es solo un aviso), se reintenta en un rato.
                    await Task.Delay(Reintento, reloj, ct);
                    await HacerAsync("reintento de la copia diaria", ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // El servidor se está apagando.
        }
    }

    private async Task<bool> HacerAsync(string motivo, CancellationToken ct)
    {
        try
        {
            return (await respaldo.HacerCopiaAsync(motivo, ct)).Exito;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Error inesperado sacando la copia de seguridad");
            return false;
        }
    }
}
