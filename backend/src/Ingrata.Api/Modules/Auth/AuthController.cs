using Ingrata.Api.Modules.Auth.Dtos;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;

namespace Ingrata.Api.Modules.Auth;

/// <summary>Autenticacion: inicio y cierre de sesion con JWT.</summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _auth;
    private readonly IBitacoraService _bitacora;

    public AuthController(IAuthService auth, IBitacoraService bitacora)
    {
        _auth = auth;
        _bitacora = bitacora;
    }

    /// <summary>
    /// Intercambia identificador y contrasena por un JWT firmado (HMAC-SHA256) valido por
    /// <c>Jwt:ExpireMinutes</c>. Las contrasenas se comparan contra un hash PBKDF2-SHA256 con
    /// sal individual; tras <c>App:LoginMaxIntentos</c> fallos en la misma ventana responde 429.
    /// </summary>
    /// <param name="solicitud">Identificador y contrasena en texto plano (HTTPS en produccion).</param>
    /// <returns>Token de acceso, fecha de expiracion y datos del usuario en sesion.</returns>
    /// <response code="200">Sesion iniciada: se devuelve el token.</response>
    /// <response code="400">Datos de entrada invalidos.</response>
    /// <response code="401">Credenciales incorrectas o cuenta desactivada.</response>
    /// <response code="429">Se alcanzo el limite de intentos fallidos.</response>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest solicitud)
    {
        var respuesta = await _auth.LoginAsync(solicitud, HttpContext);
        return Ok(respuesta);
    }

    /// <summary>
    /// Revoca el <c>jti</c> del token actual: a partir de ese momento el token deja de ser
    /// utilizable aunque no haya expirado (verificacion en cada peticion).
    /// </summary>
    /// <response code="200">Sesion cerrada y token invalidado.</response>
    /// <response code="401">Sin token valido.</response>
    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout()
    {
        await _auth.LogoutAsync(HttpContext);
        return Ok(new { mensaje = "Sesion cerrada correctamente." });
    }

    /// <summary>
    /// Renueva el token de acceso usando un token de refresh valido (rotacion de refresh token).
    /// </summary>
    /// <response code="200">Token de acceso y refresh renovados.</response>
    /// <response code="401">Token de refresh invalido, expirado o revocado.</response>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LoginResponse>> Refresh([FromBody] RefreshTokenRequest solicitud)
    {
        var respuesta = await _auth.RefreshAsync(solicitud.RefreshToken);
        return Ok(respuesta);
    }

    /// <summary>
    /// Cambia la contrasena del usuario autenticado. Valida la contrasena actual antes de
    /// establecer la nueva (hash PBKDF2-SHA256).
    /// </summary>
    /// <response code="200">Contrasena cambiada correctamente.</response>
    /// <response code="400">Datos de entrada invalidos.</response>
    /// <response code="401">Sin token valido o contrasena actual incorrecta.</response>
    [HttpPost("cambiar-contrasena")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> CambiarContrasena([FromBody] CambiarContrasenaRequest solicitud)
    {
        await _auth.CambiarContrasenaAsync(HttpContext.User.ObtenerUsuarioId(), solicitud.ContrasenaActual, solicitud.NuevaContrasena);
        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "cambio_contrasena", "Contrasena cambiada por el usuario.");
        return Ok(new { mensaje = "Contrasena cambiada correctamente." });
    }
}
