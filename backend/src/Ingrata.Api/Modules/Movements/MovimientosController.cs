using Ingrata.Api.Modules.Movements.Dtos;
using Ingrata.Api.Shared.Claims;
using Ingrata.Api.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ingrata.Api.Modules.Movements;

/// <summary>
/// Movimientos de almacen: entradas, entregas, mermas, anulaciones por reversal e historial.
/// Cada registro es atomico (SP transaccional) y el saldo nunca queda negativo.
/// </summary>
[ApiController]
[Route("api/movimientos")]
[Authorize]
public class MovimientosController : ControllerBase
{
    private readonly IMovimientoService _servicio;

    public MovimientosController(IMovimientoService servicio) => _servicio = servicio;

    /// <summary>Registra una entrada de mercancia (aumenta existencia).</summary>
    /// <response code="200">Movimiento registrado con folio y existencia resultante.</response>
    /// <response code="409">Conflicto de idempotencia o de datos.</response>
    [HttpPost("entradas")]
    [ProducesResponseType(typeof(ResultadoMovimiento), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ResultadoMovimiento>> RegistrarEntrada([FromBody] SolicitudMovimiento solicitud)
        => Registrar(1, solicitud);

    /// <summary>Registra una entrega a barra o destino (disminuye existencia; nunca bajo cero).</summary>
    /// <response code="409">SALDO_INSUFICIENTE si no hay existencia suficiente.</response>
    [HttpPost("entregas")]
    [ProducesResponseType(typeof(ResultadoMovimiento), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ResultadoMovimiento>> RegistrarEntrega([FromBody] SolicitudMovimiento solicitud)
        => Registrar(2, solicitud);

    /// <summary>Registra una merma (disminuye existencia; requiere motivo).</summary>
    /// <response code="409">SALDO_INSUFICIENTE o falta de motivo.</response>
    [HttpPost("mermas")]
    [ProducesResponseType(typeof(ResultadoMovimiento), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ResultadoMovimiento>> RegistrarMerma([FromBody] SolicitudMovimiento solicitud)
        => Registrar(3, solicitud);

    /// <summary>
    /// Anula un movimiento mediante una operacion inversa (solo Administrador). Solo puede
    /// anularse una vez: la segunda solicitud responde 409 YA_ANULADO.
    /// </summary>
    /// <response code="200">Movimiento anulado.</response>
    /// <response code="404">No existe el movimiento.</response>
    /// <response code="409">Ya anulado o imposible revertir (movimiento consumido).</response>
    [HttpPost("{id:long}/anulacion")]
    [Authorize(Roles = "Administrador")]
    [ProducesResponseType(typeof(ResultadoMovimiento), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ResultadoMovimiento>> Anular(long id, [FromBody] AnulacionRequest solicitud)
    {
        var resultado = await _servicio.AnularAsync(id, solicitud.Motivo,
            HttpContext.User.ObtenerUsuarioId());
        return Ok(resultado);
    }

    /// <summary>
    /// Historial paginado de movimientos. Un usuario ve los suyos; un Administrador ve todos
    /// (403 en caso contrario).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(RespuestaPaginada<MovimientoDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<RespuestaPaginada<MovimientoDto>>> Historial([FromQuery] FiltroMovimientos filtros)
    {
        var usuarioId = HttpContext.User.ObtenerUsuarioId();
        var esAdmin = HttpContext.User.ObtenerRol() == "Administrador";
        var resultado = await _servicio.HistorialAsync(filtros, usuarioId, esAdmin);
        return Ok(resultado);
    }

    private async Task<ActionResult<ResultadoMovimiento>> Registrar(byte tipo, SolicitudMovimiento solicitud)
    {
        var resultado = await _servicio.RegistrarAsync(tipo, solicitud,
            HttpContext.User.ObtenerUsuarioId(), HttpContext.User.ObtenerRol());
        return Ok(resultado);
    }
}
