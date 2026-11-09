using System.ComponentModel.DataAnnotations;
using Ingrata.Api.Shared.Concurrencia;
using Ingrata.Api.Shared.Opciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Ingrata.Api.Modules.Observability;

/// <summary>
/// Demostracion explicita de concurrencia segura: incrementos atomicos sobre estado compartido,
/// observacion de la maxima simultaneidad y acotamiento con <c>SemaphoreSlim</c>.
/// </summary>
[ApiController]
[Route("api/concurrencia")]
[Authorize(Roles = "Administrador")]
public class ConcurrenciaController : ControllerBase
{
    private const int MaximoIncrementos = 1000;
    private const int MaximoTareas = 50;
    private const int MaximoLimite = 16;

    private readonly ContadorConcurrencia _global;
    private readonly AppOptions _opciones;

    public ConcurrenciaController(ContadorConcurrencia global, IOptions<AppOptions> opciones)
    {
        _global = global;
        _opciones = opciones.Value;
    }

    /// <summary>
    /// Ejecuta dos fases de trabajo concurrente sobre un contador compartido:
    /// <list type="number">
    /// <item>sin limite de tareas simultaneas (<c>Task.WhenAll</c>);</item>
    /// <item>acotada con <c>SemaphoreSlim</c> para no saturar el thread pool.</item>
    /// </list>
    /// Cada incremento usa <c>Interlocked</c>: no hay perdidas aunque corran en paralelo, y el
    /// maximo de tareas simultaneas nunca supera el limite declarado. Devuelve 500 si alguna
    /// fase pierde incrementos (la invariante fallo).
    /// </summary>
    /// <param name="solicitud">Parametros opcionales de la prueba (valores por defecto configurados).</param>
    [HttpPost("demo")]
    [ProducesResponseType(typeof(DemoConcurrenciaResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DemoConcurrenciaResponse>> Demo([FromBody] DemoConcurrenciaRequest? solicitud)
    {
        var incrementos = Math.Clamp(solicitud?.Incrementos ?? _opciones.DemoIncrementos, 1, MaximoIncrementos);
        var tareas = Math.Clamp(solicitud?.Tareas ?? _opciones.DemoTareas, 1, MaximoTareas);
        var limite = Math.Clamp(solicitud?.LimiteConcurrencia ?? _opciones.DemoConcurrenciaMaxima, 1, MaximoLimite);

        var sinLimite = await EjecutarFaseAsync(incrementos, tareas, null);
        var acotada = await EjecutarFaseAsync(incrementos, tareas, limite);

        // Los contadores de fase son exclusivos de la peticion: su lectura es exacta aunque
        // otras peticiones se ejecuten en paralelo. El contador global solo se expone como
        // acumulado (monotonico) y nunca como diferencia entre lecturas.
        var esperadoGlobal = (long)incrementos * tareas * 2;
        var obtenidoGlobal = sinLimite.Obtenido + acotada.Obtenido;

        var respuesta = new DemoConcurrenciaResponse
        {
            IncrementosPorTarea = incrementos,
            Tareas = tareas,
            FaseSinLimite = sinLimite,
            FaseAcotada = acotada,
            ContadorCompartidoGlobal = _global.Valor,
            IncrementosGlobales = _global.Incrementos,
            EsperadoGlobal = esperadoGlobal,
            ObtenidoGlobal = obtenidoGlobal,
            SinPerdidasGlobal = obtenidoGlobal == esperadoGlobal &&
                               sinLimite.SinPerdidas && acotada.SinPerdidas,
            Estrategia = "Interlocked + Task.WhenAll + SemaphoreSlim; sin lock y sin espera bloqueante."
        };

        if (!respuesta.SinPerdidasGlobal)
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                codigo = "CONCURRENCIA_ROTA",
                mensaje = "El contador perdio incrementos: hay una carrera por corregir.",
                respuesta
            });

        return Ok(respuesta);
    }

    private async Task<ResultadoFase> EjecutarFaseAsync(int incrementos, int tareas, int? limite)
    {
        var medidor = new ContadorConcurrencia();
        var acumulado = new ContadorLocal();

        Task[] trabajos;
        SemaphoreSlim? semaforo = limite is null ? null : new SemaphoreSlim(limite.Value);

        try
        {
            trabajos = Enumerable.Range(0, tareas).Select(_ => Task.Run(async () =>
            {
                if (semaforo is not null)
                    await semaforo.WaitAsync();

                medidor.EntrarEnCurso();
                try
                {
                    for (var i = 0; i < incrementos; i++)
                    {
                        Interlocked.Increment(ref acumulado.Valor);
                        _global.Incrementar(1);
                        if (i % 10 == 0)
                            await Task.Yield();
                    }
                }
                finally
                {
                    medidor.SalirDeCurso();
                    semaforo?.Release();
                }
            })).ToArray();

            await Task.WhenAll(trabajos);
        }
        finally
        {
            semaforo?.Dispose();
        }

        var esperado = (long)incrementos * tareas;
        return new ResultadoFase
        {
            LimiteConcurrencia = limite,
            Esperado = esperado,
            Obtenido = Volatile.Read(ref acumulado.Valor),
            SinPerdidas = Volatile.Read(ref acumulado.Valor) == esperado,
            ConcurrenciaMaximaObservada = medidor.MaximoConcurrencia,
            Estrategia = limite is null
                ? "Task.WhenAll sin limite de simultaneidad."
                : $"SemaphoreSlim({limite.Value}): tope duro de tareas en vuelo."
        };
    }

    private sealed class ContadorLocal
    {
        public long Valor;
    }
}

/// <summary>Parametros opcionales de la demo de concurrencia.</summary>
public class DemoConcurrenciaRequest
{
    /// <summary>Incrementos atomicos por tarea (1 a 1000).</summary>
    [Range(1, 1000)]
    public int? Incrementos { get; set; }

    /// <summary>Tareas concurrentes por fase (1 a 50).</summary>
    [Range(1, 50)]
    public int? Tareas { get; set; }

    /// <summary>Maximo de tareas simultaneas en la fase acotada (1 a 16).</summary>
    [Range(1, 16)]
    public int? LimiteConcurrencia { get; set; }
}

/// <summary>Resultado de una de las dos fases de la demo.</summary>
public class ResultadoFase
{
    public int? LimiteConcurrencia { get; set; }
    public long Esperado { get; set; }
    public long Obtenido { get; set; }
    public bool SinPerdidas { get; set; }
    public long ConcurrenciaMaximaObservada { get; set; }
    public string Estrategia { get; set; } = "";
}

/// <summary>Resultado completo de la demo de concurrencia.</summary>
public class DemoConcurrenciaResponse
{
    public int IncrementosPorTarea { get; set; }
    public int Tareas { get; set; }
    public ResultadoFase FaseSinLimite { get; set; } = new();
    public ResultadoFase FaseAcotada { get; set; } = new();
    public long ContadorCompartidoGlobal { get; set; }
    public long IncrementosGlobales { get; set; }
    public long EsperadoGlobal { get; set; }
    public long ObtenidoGlobal { get; set; }
    public bool SinPerdidasGlobal { get; set; }
    public string Estrategia { get; set; } = "";
}
