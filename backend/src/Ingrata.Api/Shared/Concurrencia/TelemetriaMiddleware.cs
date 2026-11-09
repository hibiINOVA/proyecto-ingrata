using System.Diagnostics;
using Ingrata.Api.Shared.Concurrencia;

namespace Ingrata.Api.Shared.Concurrencia;

/// <summary>
/// Registra metodo, ruta, codigo de estado y duracion de cada peticion en la cola acotada de
/// telemetria. La publicacion es no bloqueante: el request nunca espera al consumidor y la
/// memoria no crece mas alla de la capacidad del canal.
/// </summary>
public sealed class TelemetriaMiddleware
{
    private readonly RequestDelegate _siguiente;
    private readonly TelemetriaService _telemetria;

    public TelemetriaMiddleware(RequestDelegate siguiente, TelemetriaService telemetria)
    {
        _siguiente = siguiente;
        _telemetria = telemetria;
    }

    public async Task InvokeAsync(HttpContext contexto)
    {
        var cronometro = Stopwatch.StartNew();
        try
        {
            await _siguiente(contexto);
        }
        finally
        {
            cronometro.Stop();
            _telemetria.Publicar(new EventoTelemetria(
                contexto.Request.Method,
                contexto.Request.Path.Value ?? "/",
                contexto.Response.StatusCode,
                cronometro.ElapsedMilliseconds));
        }
    }
}
