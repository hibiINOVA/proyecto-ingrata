using System.Net;
using System.Text.Json;

namespace Ingrata.Tests.Pruebas;

public class ApiAbiertaPruebas : PruebasApiBase
{
    public ApiAbiertaPruebas(IngrataApiFactory fabrica) : base(fabrica) { }

    [Fact(DisplayName = "API-01: contrato OpenAPI publico en /openapi/v1.json")]
    public async Task API01_ContratoDisponible()
    {
        using var cliente = Cliente();
        var respuesta = await cliente.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);

        using var documento = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync());
        var raiz = documento.RootElement;

        Assert.Equal("3.0.1", raiz.GetProperty("openapi").GetString());
        var rutas = raiz.GetProperty("paths").EnumerateObject().Count();
        Assert.True(rutas >= 20,
            $"El contrato debe documentar al menos 20 rutas (hay {rutas}).");
        Assert.True(raiz.GetProperty("components").GetProperty("securitySchemes")
            .TryGetProperty("Bearer", out _), "Debe existir el esquema de seguridad Bearer.");
    }

    [Fact(DisplayName = "API-02: login documentado sin seguridad propia y con respuesta 429")]
    public async Task API02_LoginDocumentado()
    {
        using var cliente = Cliente();
        using var documento = JsonDocument.Parse(
            await (await cliente.GetAsync("/openapi/v1.json")).Content.ReadAsStringAsync());

        var login = documento.RootElement.GetProperty("paths")
            .GetProperty("/api/auth/login").GetProperty("post");

        Assert.False(login.TryGetProperty("security", out _),
            "El login es anonimo: no debe exigir Bearer.");
        Assert.True(login.GetProperty("responses").TryGetProperty("401", out _));
        Assert.True(login.GetProperty("responses").TryGetProperty("429", out _),
            "Debe documentarse el bloqueo por intentos fallidos.");
        Assert.True(login.GetProperty("requestBody").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema").GetProperty("$ref")
            .GetString()!.Contains("LoginRequest"));
    }

    [Fact(DisplayName = "API-03: operaciones protegidas exigen Bearer y documentan 401/403")]
    public async Task API03_OperacionesProtegidas()
    {
        using var cliente = Cliente();
        using var documento = JsonDocument.Parse(
            await (await cliente.GetAsync("/openapi/v1.json")).Content.ReadAsStringAsync());

        var paths = documento.RootElement.GetProperty("paths");

        var usuarios = paths.GetProperty("/api/usuarios").GetProperty("get");
        var seguridad = usuarios.GetProperty("security");
        Assert.True(seguridad.GetArrayLength() >= 1, "Debe exigir el esquema Bearer.");
        Assert.True(seguridad[0].TryGetProperty("Bearer", out _));
        Assert.True(usuarios.GetProperty("responses").TryGetProperty("401", out _));
        Assert.True(usuarios.GetProperty("responses").TryGetProperty("403", out _));

        var anulacion = paths.GetProperty("/api/movimientos/{id}/anulacion").GetProperty("post");
        Assert.True(anulacion.GetProperty("responses").TryGetProperty("403", out _),
            "La anulacion es solo Administrador: debe documentar 403.");

        var productos = paths.GetProperty("/api/productos").GetProperty("get");
        Assert.True(productos.GetProperty("responses").TryGetProperty("401", out _));
    }

    [Fact(DisplayName = "API-04: Swagger UI disponible en /docs")]
    public async Task API04_SwaggerUi()
    {
        using var cliente = Cliente();
        var respuesta = await cliente.GetAsync("/docs/index.html");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var html = await respuesta.Content.ReadAsStringAsync();
        Assert.Contains("swagger-ui", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "API-05: cabeceras de seguridad presentes en las respuestas")]
    public async Task API05_CabecerasSeguridad()
    {
        using var cliente = Cliente();
        var respuesta = await cliente.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.True(respuesta.Headers.TryGetValues("X-Content-Type-Options", out var opciones));
        Assert.Contains("nosniff", opciones!);
        Assert.True(respuesta.Headers.TryGetValues("X-Frame-Options", out var marco));
        Assert.Contains("DENY", marco!);
        Assert.True(respuesta.Headers.Contains("Referrer-Policy"));
    }
}
