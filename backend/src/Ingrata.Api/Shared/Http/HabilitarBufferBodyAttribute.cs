using Microsoft.AspNetCore.Mvc.Filters;

namespace Ingrata.Api.Shared.Http;

/// <summary>
/// Habilita el buffer del cuerpo de la solicitud antes del enlazado de modelo,
/// de modo que el controlador pueda releerlo para distinguir un campo omitido
/// de un campo enviado como null.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class HabilitarBufferBodyAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context) =>
        context.HttpContext.Request.EnableBuffering();

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
