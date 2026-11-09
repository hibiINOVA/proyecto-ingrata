namespace Ingrata.Api.Shared.Concurrencia;

/// <summary>
/// Contador global compartido entre peticiones. Se incrementa exclusivamente con
/// <c>Interlocked</c>: cualquier numero de hilos o tareas concurrentes puede sumar sin perder
/// actualizaciones (sin race conditions) y sin bloqueos (sin <c>lock</c>).
/// </summary>
public sealed class ContadorConcurrencia
{
    private long _valor;
    private long _incrementos;
    private long _enCurso;
    private long _maximoConcurrencia;

    public long Valor => Interlocked.Read(ref _valor);
    public long Incrementos => Interlocked.Read(ref _incrementos);
    public long MaximoConcurrencia => Interlocked.Read(ref _maximoConcurrencia);

    public long Incrementar(long cantidad)
    {
        Interlocked.Add(ref _valor, cantidad);
        return Interlocked.Add(ref _incrementos, cantidad);
    }

    /// <summary>Registra la cantidad de tareas que ejecutan a la vez; conserva el maximo observado.</summary>
    public int EntrarEnCurso()
    {
        var actual = (int)Interlocked.Increment(ref _enCurso);
        ActualizarMaximo(actual);
        return actual;
    }

    public void SalirDeCurso() => Interlocked.Decrement(ref _enCurso);

    private void ActualizarMaximo(int candidato)
    {
        long maximo;
        while (candidato > (maximo = Volatile.Read(ref _maximoConcurrencia)))
        {
            if (Interlocked.CompareExchange(ref _maximoConcurrencia, candidato, maximo) == maximo)
                break;
        }
    }
}
