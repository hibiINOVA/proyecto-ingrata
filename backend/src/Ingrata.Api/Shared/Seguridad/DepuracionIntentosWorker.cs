using Ingrata.Api.Shared.Seguridad;

namespace Ingrata.Api.Shared.Seguridad;

/// <summary>
/// Barrido periodico (cada minuto) de las ventanas de intentos de login vencidas: garantiza que
/// el diccionario en memoria no crezca de forma indefinida aunque lleguen identificadores nuevos
/// a cada instante.
/// </summary>
public sealed class DepuracionIntentosWorker : BackgroundService
{
    private readonly IControlIntentosLogin _control;
    private readonly ILogger<DepuracionIntentosWorker> _logger;

    public DepuracionIntentosWorker(IControlIntentosLogin control, ILogger<DepuracionIntentosWorker> logger)
    {
        _control = control;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken cancelacion)
    {
        using var temporizador = new PeriodicTimer(TimeSpan.FromMinutes(1));

        try
        {
            while (await temporizador.WaitForNextTickAsync(cancelacion))
            {
                var borradas = _control.LimpiarExpirados();
                if (borradas > 0)
                    _logger.LogDebug("Ventanas de login expiradas eliminadas: {Cantidad}.", borradas);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Depuracion de intentos detenida por cierre de la aplicacion.");
        }
    }
}
