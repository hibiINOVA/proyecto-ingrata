using System.Net;
using System.Net.Http.Json;

namespace Ingrata.Tests.Pruebas;

public class ConcurrenciaPruebas : PruebasApiBase
{
    public ConcurrenciaPruebas(IngrataApiFactory fabrica) : base(fabrica) { }

    [Fact(DisplayName = "CON-01: la demo de concurrencia no pierde incrementos y respeta el tope")]
    public async Task CON01_DemoSinPerdidas()
    {
        var token = await LoginAdminAsync();
        using var cliente = Cliente(token);

        var respuesta = await cliente.PostAsJsonAsync("/api/concurrencia/demo",
            new { incrementos = 50, tareas = 8, limiteConcurrencia = 3 });

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var demo = await respuesta.Content.ReadFromJsonAsync<DemoConcurrenciaJson>();
        Assert.NotNull(demo);

        Assert.True(demo!.SinPerdidasGlobal, "El contador compartido perdio incrementos.");
        Assert.Equal(demo.EsperadoGlobal, demo.ObtenidoGlobal);
        Assert.True(demo.IncrementosGlobales >= demo.EsperadoGlobal);

        Assert.True(demo.FaseSinLimite.SinPerdidas);
        Assert.Equal(8L * 50, demo.FaseSinLimite.Obtenido);

        Assert.True(demo.FaseAcotada.SinPerdidas);
        Assert.True(demo.FaseAcotada.ConcurrenciaMaximaObservada <= 3,
            "El SemaphoreSlim no contuvo la simultaneidad.");
    }

    [Fact(DisplayName = "CON-02: peticiones concurrentes no pierden incrementos del contador global")]
    public async Task CON02_ContadorGlobalConcurrente()
    {
        var token = await LoginAdminAsync();

        long globalBase;
        using (var sonda = Cliente(token))
        {
            var antes = await SondaAsync(sonda);
            globalBase = antes;
        }

        // 5 peticiones simultaneas, cada una suma 2 * 20 * 5 = 200 incrementos.
        var clientes = Enumerable.Range(0, 5).Select(_ => Cliente(token)).ToList();
        try
        {
            var disparos = clientes
                .Select(c => c.PostAsJsonAsync("/api/concurrencia/demo",
                    new { incrementos = 20, tareas = 5, limiteConcurrencia = 4 }))
                .ToArray();
            var respuestas = await Task.WhenAll(disparos);

            foreach (var respuesta in respuestas)
            {
                Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
                var demo = await respuesta.Content.ReadFromJsonAsync<DemoConcurrenciaJson>();
                Assert.True(demo!.SinPerdidasGlobal);
                Assert.True(demo.FaseAcotada.SinPerdidas);
                Assert.True(demo.FaseAcotada.ConcurrenciaMaximaObservada <= 4);
            }
        }
        finally
        {
            foreach (var cliente in clientes)
                cliente.Dispose();
        }

        using var despues = Cliente(token);
        var globalFinal = await SondaAsync(despues);

        // 5 llamadas * 200 incrementos + 2 de la sonda final.
        Assert.Equal(globalBase + 1000 + 2, globalFinal);
    }

    [Fact(DisplayName = "CON-03: la cola acotada de telemetria agrega eventos concurrentes")]
    public async Task CON03_TelemetriaProcesaEventos()
    {
        var token = await LoginAdminAsync();
        using var cliente = Cliente(token);

        var disparos = Enumerable.Range(0, 12)
            .Select(_ => cliente.GetAsync("/health"))
            .ToArray();
        var respuestas = await Task.WhenAll(disparos);
        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        TelemetriaJson? resumen = null;
        for (var intento = 0; intento < 30; intento++)
        {
            var respuesta = await cliente.GetAsync("/api/telemetria");
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            resumen = await respuesta.Content.ReadFromJsonAsync<TelemetriaJson>();

            var salud = resumen!.Rutas.Where(r => r.Ruta == "/health").Sum(r => r.Total);
            if (salud >= 12)
                break;

            await Task.Delay(200);
        }

        Assert.NotNull(resumen);
        Assert.True(resumen!.ColaCapacidad >= 10, "La cola debe ser acotada.");
        Assert.True(resumen.EventosProcesados > 0);
        Assert.True(resumen.Rutas.Count > 0);

        var totalSalud = resumen.Rutas.Where(r => r.Ruta == "/health").Sum(r => r.Total);
        Assert.True(totalSalud >= 12, "El consumidor unico no proceso los eventos concurrentes.");
    }

    [Fact(DisplayName = "CON-04: bloqueo por fuerza bruta responde 429 LIMITE_ALCANZADO")]
    public async Task CON04_BloqueoPorFuerzaBruta()
    {
        var identificador = $"bloq-{Guid.NewGuid():N}"[..16];
        using var cliente = Cliente();
        var traza = new List<string>();

        for (var intento = 1; intento <= 4; intento++)
        {
            var respuesta = await cliente.PostAsJsonAsync("/api/auth/login",
                new { identificador, password = "contrasena-mala" });
            traza.Add($"intento{intento}={(int)respuesta.StatusCode}");
            Assert.True(respuesta.StatusCode == HttpStatusCode.Unauthorized,
                $"Se esperaba 401. Traza: {string.Join(", ", traza)}");
        }

        var quinto = await cliente.PostAsJsonAsync("/api/auth/login",
            new { identificador, password = "contrasena-mala" });
        traza.Add($"quinto={(int)quinto.StatusCode}:{await quinto.Content.ReadAsStringAsync()}");
        Assert.True(quinto.StatusCode == HttpStatusCode.TooManyRequests,
            $"Se esperaba 429 en el quinto intento. Traza: {string.Join(", ", traza)}");

        // Bloqueado: ni siquiera se evalua la contrasena.
        var sexto = await cliente.PostAsJsonAsync("/api/auth/login",
            new { identificador, password = "contrasena-mala" });
        traza.Add($"sexto={(int)sexto.StatusCode}:{await sexto.Content.ReadAsStringAsync()}");
        Assert.True(sexto.StatusCode == HttpStatusCode.TooManyRequests,
            $"Se esperaba 429 aun bloqueado. Traza: {string.Join(", ", traza)}");

        var error = await LeerErrorAsync(quinto);
        Assert.Equal("LIMITE_ALCANZADO", error!.Codigo);
    }

    [Fact(DisplayName = "CON-05: telemetria y demo exiguen rol Administrador")]
    public async Task CON05_RequiereAdministrador()
    {
        var admin = await LoginAdminAsync();
        var (almacenista, _) = await CrearAlmacenistaAsync(admin);

        using var cliente = Cliente(almacenista);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/telemetria")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cliente.PostAsJsonAsync("/api/concurrencia/demo", new { })).StatusCode);

        using var anonimo = Cliente();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/telemetria")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonimo.PostAsJsonAsync("/api/concurrencia/demo", new { })).StatusCode);
    }

    private static async Task<long> SondaAsync(HttpClient cliente)
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/concurrencia/demo",
            new { incrementos = 1, tareas = 1, limiteConcurrencia = 1 });
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var demo = await respuesta.Content.ReadFromJsonAsync<DemoConcurrenciaJson>();
        Assert.NotNull(demo);
        Assert.True(demo!.SinPerdidasGlobal);
        return demo.ContadorCompartidoGlobal;
    }
}
