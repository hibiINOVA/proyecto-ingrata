using System.Collections.Concurrent;
using System.Threading.Channels;
using Ingrata.Api.Shared.Opciones;
using Microsoft.Extensions.Options;

namespace Ingrata.Api.Shared.Concurrencia;

public sealed record EventoTelemetria(string Metodo, string Ruta, int Estado, long DuracionMs);

/// <summary>Resumen de la telemetria en memoria.</summary>
public sealed class ResumenTelemetria
{
    public int ColaCapacidad { get; set; }
    public long EventosProcesados { get; set; }
    public long EventosDescartados { get; set; }
    public List<RutaTelemetria> Rutas { get; set; } = new();
}

/// <summary>Contador agregado de una combinacion metodo + ruta + estado.</summary>
public sealed class RutaTelemetria
{
    public string Metodo { get; set; } = "";
    public string Ruta { get; set; } = "";
    public int Estado { get; set; }
    public long Total { get; set; }
    public double PromedioMs { get; set; }
    public long MaximoMs { get; set; }
}

/// <summary>Contador agregado por clave; actualizado solo con operaciones atomicas.</summary>
public sealed class ContadorRuta
{
    private long _total;
    private long _sumaMs;
    private long _maxMs;

    public void Registrar(long duracionMs)
    {
        Interlocked.Increment(ref _total);
        Interlocked.Add(ref _sumaMs, duracionMs);

        long max;
        while (duracionMs > (max = Volatile.Read(ref _maxMs)))
        {
            if (Interlocked.CompareExchange(ref _maxMs, duracionMs, max) == max)
                break;
        }
    }

    public (long Total, double PromedioMs, long MaxMs) Leer()
    {
        var total = Volatile.Read(ref _total);
        var suma = Volatile.Read(ref _sumaMs);
        return (total, total == 0 ? 0 : Math.Round(suma / (double)total, 2), Volatile.Read(ref _maxMs));
    }
}

/// <summary>
/// Canal acotado de eventos de telemetria: los productores (middleware) nunca esperan ni
/// acumulan en listas sin tope; si la cola esta llena el evento se descarta y se cuenta.
/// Un unico consumidor (BackgroundService) agrega en un ConcurrentDictionary, lo que elimina
/// condiciones de carrera sobre los contadores y mantiene la memoria acotada.
/// </summary>
public sealed class TelemetriaService
{
    public const int CapacidadPorDefecto = 1000;
    private const int MaximoRutas = 500;

    private readonly Channel<EventoTelemetria> _cola;
    private readonly ConcurrentDictionary<string, ContadorRuta> _rutas = new();
    private long _procesados;
    private long _descartados;

    public TelemetriaService(IOptionsMonitor<AppOptions> opciones)
    {
        var capacidad = Math.Max(10, opciones.CurrentValue.TelemetriaColaCapacidad);
        Capacidad = capacidad;
        _cola = Channel.CreateBounded<EventoTelemetria>(new BoundedChannelOptions(capacidad)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite
        });
    }

    public int Capacidad { get; }

    public IAsyncEnumerable<EventoTelemetria> LeerAsync(CancellationToken cancelacion) =>
        _cola.Reader.ReadAllAsync(cancelacion);

    /// <summary>Publicacion no bloqueante: nunca espera I/O ni crece sin limite.</summary>
    public bool Publicar(EventoTelemetria evento)
    {
        if (_cola.Writer.TryWrite(evento))
            return true;

        Interlocked.Increment(ref _descartados);
        return false;
    }

    public void Acumular(EventoTelemetria evento)
    {
        if (_rutas.Count >= MaximoRutas && !_rutas.ContainsKey(Clave(evento)))
            return;

        var contador = _rutas.GetOrAdd(Clave(evento), _ => new ContadorRuta());
        contador.Registrar(evento.DuracionMs);
        Interlocked.Increment(ref _procesados);
    }

    public ResumenTelemetria LeerResumen()
    {
        var rutas = _rutas
            .Select(par =>
            {
                var (metodo, ruta, estado) = DescomponerClave(par.Key);
                var (total, promedio, maximo) = par.Value.Leer();
                return new RutaTelemetria
                {
                    Metodo = metodo,
                    Ruta = ruta,
                    Estado = estado,
                    Total = total,
                    PromedioMs = promedio,
                    MaximoMs = maximo
                };
            })
            .OrderByDescending(r => r.Total)
            .Take(100)
            .ToList();

        return new ResumenTelemetria
        {
            ColaCapacidad = Capacidad,
            EventosProcesados = Interlocked.Read(ref _procesados),
            EventosDescartados = Interlocked.Read(ref _descartados),
            Rutas = rutas
        };
    }

    private static string Clave(EventoTelemetria e) => $"{e.Metodo} {Normalizar(e.Ruta)} {e.Estado}";

    private static (string Metodo, string Ruta, int Estado) DescomponerClave(string clave)
    {
        var partes = clave.Split(' ');
        var estado = partes.Length > 0 && int.TryParse(partes[^1], out var s) ? s : 0;
        var metodo = partes.Length > 0 ? partes[0] : "";
        var ruta = partes.Length > 2 ? string.Join(' ', partes[1..^1]) : "/";
        return (metodo, ruta, estado);
    }

    /// <summary>Sustituye segmentos numericos por <c>:id</c> para no multiplicar claves en memoria.</summary>
    public static string Normalizar(string ruta)
    {
        if (string.IsNullOrEmpty(ruta))
            return "/";

        var segmentos = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segmentos.Length; i++)
        {
            if (segmentos[i].Length > 0 && segmentos[i].All(char.IsDigit))
                segmentos[i] = ":id";
        }

        return "/" + string.Join('/', segmentos);
    }
}

/// <summary>Consumidor unico de la cola: agrega eventos sin bloquear el hilo de peticion.</summary>
public sealed class TelemetriaWorker : BackgroundService
{
    private readonly TelemetriaService _telemetria;
    private readonly ILogger<TelemetriaWorker> _logger;

    public TelemetriaWorker(TelemetriaService telemetria, ILogger<TelemetriaWorker> logger)
    {
        _telemetria = telemetria;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken cancelacion)
    {
        try
        {
            await foreach (var evento in _telemetria.LeerAsync(cancelacion))
                _telemetria.Acumular(evento);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Telemetria detenida por cierre de la aplicacion.");
        }
    }
}
