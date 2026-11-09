namespace Ingrata.Api.Shared.Seguridad;

/// <summary>
/// Cabeceras de seguridad en todas las respuestas (datos: sin MIME sniffing, sin framing
/// externo, sin referrer) y <c>Cache-Control: no-store</c> en las rutas de autenticacion para
/// que los tokens no queden en cachés de proxy o navegador.
/// </summary>
public sealed class CabecerasSeguridadMiddleware
{
    private readonly RequestDelegate _siguiente;

    public CabecerasSeguridadMiddleware(RequestDelegate siguiente) => _siguiente = siguiente;

    public async Task InvokeAsync(HttpContext contexto)
    {
        var respuesta = contexto.Response;
        respuesta.Headers["X-Content-Type-Options"] = "nosniff";
        respuesta.Headers["X-Frame-Options"] = "DENY";
        respuesta.Headers["Referrer-Policy"] = "no-referrer";
        respuesta.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        respuesta.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        respuesta.Headers["Cross-Origin-Resource-Policy"] = "same-origin";

        var ruta = contexto.Request.Path.Value ?? "";
        if (ruta.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase) ||
            ruta.StartsWith("/api/usuarios", StringComparison.OrdinalIgnoreCase))
            respuesta.Headers["Cache-Control"] = "no-store";

        await _siguiente(contexto);
    }
}
