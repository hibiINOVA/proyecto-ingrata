using System.Collections.Concurrent;
using Ingrata.Api.Shared.Errores;
using Ingrata.Api.Shared.Opciones;
using Microsoft.Extensions.Options;

namespace Ingrata.Api.Shared.Seguridad;

public interface IControlIntentosLogin
{
    /// <summary>Lanza ExcepcionDeNegocio (429) si la clave ya agoto la ventana de intentos.</summary>
    void VerificarPermitido(string clave);

    /// <summary>Registra un intento fallido. Devuelve true si con este intento se alcanzo el limite.</summary>
    bool RegistrarFallo(string clave);

    /// <summary>Reinicia el contador tras un acceso valido.</summary>
    void RegistrarExito(string clave);

    /// <summary>Elimina las ventanas vencidas. Devuelve cuantas entradas se borraron.</summary>
    int LimpiarExpirados();
}

/// <summary>
/// Bloqueo temporal por fuerza bruta sobre la clave <c>identificador|ip</c>.
/// Estado en memoria con <c>ConcurrentDictionary</c> e incrementos atomicos (<c>Interlocked</c>):
/// sin bloqueos de hilos (solo operaciones atomicas) y sin fugas de memoria: cada entrada lleva
/// su propia fecha de vencimiento, se elimina solo cuando esa ventana termino (nunca una activa)
/// y el barrido periodico esta alojado en un <c>BackgroundService</c>.
/// </summary>
public sealed class ControlIntentosLogin : IControlIntentosLogin
{
    private const int UmbralLimpieza = 512;
    private const int CapacidadMaxima = 20_000;

    private sealed class Estado
    {
        public long VenceUtcTicks;
        public int Fallos;
    }

    private readonly ConcurrentDictionary<string, Estado> _estados = new();
    private readonly IOptionsMonitor<AppOptions> _opciones;

    public ControlIntentosLogin(IOptionsMonitor<AppOptions> opciones) => _opciones = opciones;

    private long VentanaTicks =>
        Math.Max(1, _opciones.CurrentValue.LoginVentanaMinutos) * TimeSpan.TicksPerMinute;

    private int MaxIntentos => Math.Max(1, _opciones.CurrentValue.LoginMaxIntentos);

    public void VerificarPermitido(string clave)
    {
        if (!_estados.TryGetValue(clave, out var estado))
            return;

        if (Volatile.Read(ref estado.VenceUtcTicks) < DateTime.UtcNow.Ticks)
            return;

        if (Volatile.Read(ref estado.Fallos) >= MaxIntentos)
            throw new ExcepcionDeNegocio(CodigosError.LimiteAlcanzado,
                "Demasiados intentos fallidos. Intente de nuevo en unos minutos.", 429);
    }

    public bool RegistrarFallo(string clave)
    {
        AsegurarCapacidad(clave);

        var ahora = DateTime.UtcNow.Ticks;
        var vencimientoNuevo = ahora + VentanaTicks;
        var estado = _estados.GetOrAdd(clave, _ => new Estado { VenceUtcTicks = vencimientoNuevo });

        var vence = Volatile.Read(ref estado.VenceUtcTicks);
        if (vence < ahora)
        {
            // La ventana anterior ya expiro: quien gane la carrera reinicia el contador.
            if (Interlocked.CompareExchange(ref estado.VenceUtcTicks, vencimientoNuevo, vence) == vence)
                Volatile.Write(ref estado.Fallos, 0);
            else
                vence = Volatile.Read(ref estado.VenceUtcTicks);
        }

        var fallos = Interlocked.Increment(ref estado.Fallos);

        if (_estados.Count >= UmbralLimpieza)
            LimpiarExpirados();

        return fallos >= MaxIntentos && Volatile.Read(ref estado.VenceUtcTicks) >= ahora;
    }

    public void RegistrarExito(string clave) => _estados.TryRemove(clave, out _);

    public int LimpiarExpirados()
    {
        var ahora = DateTime.UtcNow.Ticks;
        var borradas = 0;

        foreach (var par in _estados)
        {
            if (Volatile.Read(ref par.Value.VenceUtcTicks) < ahora &&
                _estados.TryRemove(par.Key, out _))
                borradas++;
        }

        return borradas;
    }

    private void AsegurarCapacidad(string clave)
    {
        if (_estados.Count < CapacidadMaxima || _estados.ContainsKey(clave))
            return;

        LimpiarExpirados();

        var intentos = 0;
        while (_estados.Count >= CapacidadMaxima && intentos++ < 3)
        {
            foreach (var claveExistente in _estados.Keys.Take(16))
                if (_estados.TryRemove(claveExistente, out _))
                    break;
        }
    }
}
