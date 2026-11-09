using Ingrata.Api.Shared.Datos;
using Ingrata.Api.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ingrata.Api.Modules.Dashboard;

/// <summary>Resumen de existencias y totales de movimientos.</summary>
[ApiController]
[Route("api")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly IDashboardService _dashboard;

    public DashboardController(IDashboardService dashboard) => _dashboard = dashboard;

    /// <summary>
    /// Devuelve existencias por producto y totales de entradas, entregas y mermas,
    /// con filtros de fecha opcionales y la hora local ya convertida.
    /// </summary>
    [HttpGet("dashboard")]
    [ProducesResponseType(typeof(DashboardDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DashboardDto>> Obtener([FromQuery] FiltroDashboard filtro)
        => Ok(await _dashboard.ObtenerAsync(filtro));
}

/// <summary>Fila de la bitacora de auditoria.</summary>
public class BitacoraDto
{
    public long Id { get; set; }
    public DateTime FechaUtc { get; set; }
    public int? UsuarioId { get; set; }
    public string? Usuario { get; set; }
    public string Evento { get; set; } = "";
    public string? Detalle { get; set; }
}

/// <summary>Bitacora de auditoria: accesos, cambios de catalogo y usuarios (solo Administrador).</summary>
[ApiController]
[Route("api/bitacora")]
[Authorize(Roles = "Administrador")]
public class BitacoraController : ControllerBase
{
    private readonly IngrataDbContext _db;

    public BitacoraController(IngrataDbContext db) => _db = db;

    /// <summary>Devuelve la bitacora paginada, del evento mas reciente al mas antiguo.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(RespuestaPaginada<BitacoraDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<RespuestaPaginada<BitacoraDto>>> Listar([FromQuery] int pagina = 1)
    {
        pagina = Math.Max(1, pagina);
        const int tamano = 50;

        var consulta = _db.Bitacora.AsNoTracking();
        var total = await consulta.CountAsync();

        var elementos = await consulta
            .OrderByDescending(b => b.FechaUtc)
            .ThenByDescending(b => b.Id)
            .Skip((pagina - 1) * tamano)
            .Take(tamano)
            .Select(b => new BitacoraDto
            {
                Id = b.Id,
                FechaUtc = b.FechaUtc,
                UsuarioId = b.UsuarioId,
                Usuario = b.Usuario != null ? b.Usuario.NombreCompleto : null,
                Evento = b.Evento,
                Detalle = b.Detalle
            })
            .ToListAsync();

        foreach (var item in elementos)
            item.FechaUtc = DateTime.SpecifyKind(item.FechaUtc, DateTimeKind.Utc);

        return Ok(new RespuestaPaginada<BitacoraDto>
        {
            Pagina = pagina,
            Tamano = tamano,
            Total = total,
            Elementos = elementos
        });
    }
}
