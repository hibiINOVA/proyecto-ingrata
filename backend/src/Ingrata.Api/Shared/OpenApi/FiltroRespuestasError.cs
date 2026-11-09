using Ingrata.Api.Shared.Errores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Ingrata.Api.Shared.OpenApi;

/// <summary>
/// Enriquece cada operacion del contrato OpenAPI con: agrupacion por recurso (tags) y las
/// respuestas de error tipicas de la API (400/401/403/404/409/429) documentadas con su cuerpo
/// <c>{ codigo, mensaje }</c>.
/// </summary>
public sealed class FiltroRespuestasError : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext contexto)
    {
        operation.Summary = Normalizar(operation.Summary);
        operation.Description = Normalizar(operation.Description);

        var metodoHttp = (contexto.ApiDescription.HttpMethod ?? "GET").ToUpperInvariant();
        var esEscritura = metodoHttp is "POST" or "PUT" or "PATCH" or "DELETE";

        var autorizacion = contexto.MethodInfo.DeclaringType?
            .GetCustomAttributes(true).OfType<AuthorizeAttribute>().ToList() ?? new List<AuthorizeAttribute>();
        autorizacion.AddRange(contexto.MethodInfo.GetCustomAttributes(true).OfType<AuthorizeAttribute>());

        if (operation.Tags is null || operation.Tags.Count == 0)
        {
            var tag = TagDeRuta(contexto.ApiDescription.RelativePath);
            operation.Tags = new List<OpenApiTag> { new() { Name = tag } };
        }

        var requiereAuth = autorizacion.Count > 0;
        var esAdmin = autorizacion.Any(a => !string.IsNullOrWhiteSpace(a.Roles));
        var esAnonimo = contexto.MethodInfo.GetCustomAttributes(true).OfType<AllowAnonymousAttribute>().Any() ||
                        contexto.MethodInfo.DeclaringType?
                            .GetCustomAttributes(true).OfType<AllowAnonymousAttribute>().Any() == true;

        if (requiereAuth && !esAnonimo)
        {
            operation.Security = new List<OpenApiSecurityRequirement>
            {
                new()
                {
                    [new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    }] = Array.Empty<string>()
                }
            };
        }

        if (requiereAuth)
            Agregar(operation, "401", "No autenticado: falta o expiro el token JWT.", esquemaError());

        if (esAdmin)
            Agregar(operation, "403", "Sin permiso: el rol del token no alcanza para este recurso.", esquemaError());

        if (esEscritura)
            Agregar(operation, "400", "Validacion: los datos enviados no son correctos.", esquemaError());

        var ruta = contexto.ApiDescription.RelativePath ?? "";
        if (ruta.Contains('{'))
            Agregar(operation, "404", "Recurso inexistente.", esquemaError());

        if (esEscritura && EsRecursoDeDatos(ruta))
            Agregar(operation, "409", "Conflicto con el estado actual del recurso (saldo insuficiente, duplicado, registro inmutable).",
                esquemaError());

        if (ruta.Contains("auth/login", StringComparison.OrdinalIgnoreCase))
            Agregar(operation, "429", "Limite de intentos fallidos de autenticacion alcanzado (LIMITE_ALCANZADO).",
                esquemaError());

        static OpenApiSchema esquemaError() => new()
        {
            Type = "object",
            Required = new HashSet<string> { "codigo", "mensaje" },
            Properties = new Dictionary<string, OpenApiSchema>
            {
                ["codigo"] = new() { Type = "string", Example = new OpenApiString(CodigosError.Conflicto) },
                ["mensaje"] = new() { Type = "string" }
            }
        };
    }

    private static void Agregar(OpenApiOperation operation, string codigo, string descripcion,
        OpenApiSchema esquema)
    {
        if (operation.Responses.ContainsKey(codigo))
            return;

        operation.Responses[codigo] = new OpenApiResponse
        {
            Description = descripcion,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new() { Schema = esquema }
            }
        };
    }

    private static string? Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var lineas = texto.Split(new[] { "\r\n", "\n", "\r" },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(' ', lineas);
    }

    private static bool EsRecursoDeDatos(string ruta) =>
        ruta.StartsWith("api/productos", StringComparison.OrdinalIgnoreCase) ||
        ruta.StartsWith("api/categorias", StringComparison.OrdinalIgnoreCase) ||
        ruta.StartsWith("api/marcas", StringComparison.OrdinalIgnoreCase) ||
        ruta.StartsWith("api/movimientos", StringComparison.OrdinalIgnoreCase) ||
        ruta.StartsWith("api/usuarios", StringComparison.OrdinalIgnoreCase);

    private static string TagDeRuta(string? ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta))
            return "general";

        var segmentos = ruta.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var indiceApi = Array.IndexOf(segmentos, "api");
        var recurso = indiceApi >= 0 && indiceApi + 1 < segmentos.Length
            ? segmentos[indiceApi + 1]
            : segmentos[0];

        return recurso switch
        {
            "auth" => "Autenticacion",
            "usuarios" => "Usuarios",
            "productos" => "Catalogo",
            "categorias" => "Catalogo",
            "marcas" => "Catalogo",
            "movimientos" => "Movimientos",
            "dashboard" => "Dashboard",
            "bitacora" => "Bitacora",
            "telemetria" => "Concurrencia",
            "concurrencia" => "Concurrencia",
            "health" => "Salud",
            _ => recurso
        };
    }
}
