using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ingrata.Api.Modules.Salud;

/// <summary>Salud del servicio (usado por healthchecks de Docker Compose y monitores).</summary>
[ApiController]
[Route("health")]
public class SaludController : ControllerBase
{
    /// <summary>
    /// Devuelve <c>{ estado: "ok", fechaUtc }</c> si el proceso responde. No requiere sesion.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SaludDto), StatusCodes.Status200OK)]
    public ActionResult<SaludDto> Obtener() =>
        Ok(new SaludDto { Estado = "ok", FechaUtc = DateTime.UtcNow });
}

/// <summary>Respuesta del healthcheck.</summary>
public class SaludDto
{
    public string Estado { get; set; } = "";
    public DateTime FechaUtc { get; set; }
}
