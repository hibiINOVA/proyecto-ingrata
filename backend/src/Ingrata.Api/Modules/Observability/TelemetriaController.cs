using Ingrata.Api.Shared.Concurrencia;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ingrata.Api.Modules.Observability;

/// <summary>
/// Telemetria de peticiones: contadores agregados por un consumidor unico que lee de una cola
/// acotada (memoria limitada, sin bloqueos del hilo de peticion).
/// </summary>
[ApiController]
[Route("api/telemetria")]
[Authorize(Roles = "Administrador")]
public class TelemetriaController : ControllerBase
{
    private readonly TelemetriaService _telemetria;

    public TelemetriaController(TelemetriaService telemetria) => _telemetria = telemetria;

    /// <summary>
    /// Devuelve los contadores de telemetria: capacidad de la cola, eventos procesados,
    /// eventos descartados (cola llena) y las rutas mas consultadas con su duracion promedio.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ResumenTelemetria), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public ActionResult<ResumenTelemetria> Obtener() => Ok(_telemetria.LeerResumen());
}
