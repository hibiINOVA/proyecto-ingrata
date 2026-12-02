using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Ingrata.Api.Modules.Auth.Dtos;
using Microsoft.EntityFrameworkCore;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Datos;
using Ingrata.Api.Shared.Errores;
using Ingrata.Api.Shared.Opciones;
using Ingrata.Api.Shared.Seguridad;
using Ingrata.Api.Shared.Validacion;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Ingrata.Api.Modules.Auth;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest solicitud, HttpContext contexto);
    Task<LoginResponse> RefreshAsync(string refreshToken);
    Task CambiarContrasenaAsync(int usuarioId, string contrasenaActual, string nuevaContrasena);
    Task LogoutAsync(HttpContext contexto);
}

public sealed class AuthService : IAuthService
{
    private readonly IUsuarioRepositorio _usuarios;
    private readonly IJwtTokenService _tokens;
    private readonly IBitacoraService _bitacora;
    private readonly IControlIntentosLogin _intentos;
    private readonly IngrataDbContext _db;
    private readonly JwtOptions _opciones;

    public AuthService(IUsuarioRepositorio usuarios, IJwtTokenService tokens,
        IBitacoraService bitacora, IControlIntentosLogin intentos,
        IngrataDbContext db, IOptions<JwtOptions> opciones)
    {
        _usuarios = usuarios;
        _tokens = tokens;
        _bitacora = bitacora;
        _intentos = intentos;
        _db = db;
        _opciones = opciones.Value;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest solicitud, HttpContext contexto)
    {
        var identificador = solicitud.Identificador.Trim();
        var clave = Clave(identificador, contexto);

        // Bloqueo por fuerza bruta: se verifica ANTES de tocar la base de datos, de modo que
        // una identidad bloqueada no genera consultas ni escrituras en bitacora.
        _intentos.VerificarPermitido(clave);

        var usuario = await _usuarios.PorIdentificadorAsync(identificador);

        if (usuario is null || !PasswordHasher.Verify(solicitud.Password, usuario.PasswordHash))
        {
            var bloqueado = _intentos.RegistrarFallo(clave);

            await _bitacora.RegistrarAsync("acceso_rechazado", usuario?.Id,
                bloqueado
                    ? $"Intento fallido que alcanzo el limite para '{identificador}'."
                    : $"Login fallido para el identificador '{identificador}'.");

            if (bloqueado)
                throw new ExcepcionDeNegocio(CodigosError.LimiteAlcanzado,
                    "Demasiados intentos fallidos. Intente de nuevo en unos minutos.", 429);

            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado,
                "Identificador o contrasena incorrectos.", 401);
        }

        _intentos.RegistrarExito(clave);

        if (!usuario.Activo)
        {
            await _bitacora.RegistrarAsync("acceso_rechazado", usuario.Id,
                $"Intento de login con cuenta desactivada '{identificador}'.");
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado,
                "La cuenta esta desactivada. Contacte al administrador.", 401);
        }

        var (token, expiraUtc, _) = _tokens.CrearAcceso(usuario);
        var (refreshToken, refreshExpiraUtc, refreshJti) = _tokens.CrearRefresh(usuario);

        await _bitacora.RegistrarAsync("login", usuario.Id,
            $"Sesion iniciada por '{identificador}'.");

        return new LoginResponse
        {
            Token = token,
            RefreshToken = refreshToken,
            ExpiraUtc = expiraUtc,
            RefreshExpiraUtc = refreshExpiraUtc,
            Usuario = new UsuarioSesionDto
            {
                Id = usuario.Id,
                Identificador = usuario.Identificador,
                NombreCompleto = usuario.NombreCompleto,
                RolId = usuario.RolId,
                Rol = usuario.Rol?.Nombre ?? ""
            }
        };
    }

    public async Task<LoginResponse> RefreshAsync(string refreshToken)
    {
        var principal = ValidarRefreshToken(refreshToken);
        var usuarioIdTexto = principal.FindFirstValue("usuario_id");
        if (!int.TryParse(usuarioIdTexto, out var usuarioId))
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado, "Token de refresh invalido.", 401);

        var usuario = await _usuarios.PorIdAsync(usuarioId);
        if (usuario is null || !usuario.Activo || usuario.SesionesRevocadas)
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado, "Usuario no valido o sesiones revocadas.", 401);

        var jtiTexto = principal.FindFirstValue("jti");
        if (Guid.TryParse(jtiTexto, out var jti) &&
            await _db.SesionesRevocadas.AnyAsync(s => s.Jti == jti))
        {
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado, "Token de refresh revocado.", 401);
        }

        // Revocar el refresh token usado y emitir uno nuevo (rotacion)
        await _usuarios.RevocarSesionAsync(jti, DateTime.UtcNow.AddDays(1));

        var (token, expiraUtc, _) = _tokens.CrearAcceso(usuario);
        var (nuevoRefresh, nuevoRefreshExpira, _) = _tokens.CrearRefresh(usuario);

        await _bitacora.RegistrarAsync("refresh_token", usuarioId, "Token de acceso renovado.");

        return new LoginResponse
        {
            Token = token,
            RefreshToken = nuevoRefresh,
            ExpiraUtc = expiraUtc,
            RefreshExpiraUtc = nuevoRefreshExpira,
            Usuario = new UsuarioSesionDto
            {
                Id = usuario.Id,
                Identificador = usuario.Identificador,
                NombreCompleto = usuario.NombreCompleto,
                RolId = usuario.RolId,
                Rol = usuario.Rol?.Nombre ?? ""
            }
        };
    }

    private ClaimsPrincipal ValidarRefreshToken(string token)
    {
        var clave = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_opciones.Key));
        var validaciones = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _opciones.Issuer,
            ValidateAudience = true,
            ValidAudience = _opciones.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = clave,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };

        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(token, validaciones, out var validatedToken);

        if (principal.FindFirstValue("tipo") != "refresh")
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado, "El token no es un token de refresh.", 401);

        return principal;
    }

    public async Task CambiarContrasenaAsync(int usuarioId, string contrasenaActual, string nuevaContrasena)
    {
        var usuario = await _usuarios.PorIdAsync(usuarioId);
        if (usuario is null)
            throw new ExcepcionDeNegocio(CodigosError.NoEncontrado, "El usuario no existe.", 404);

        if (!PasswordHasher.Verify(contrasenaActual, usuario.PasswordHash))
            throw new ExcepcionDeNegocio(CodigosError.NoAutenticado, "La contrasena actual es incorrecta.", 401);

        usuario.PasswordHash = PasswordHasher.Hash(nuevaContrasena);
        await _usuarios.EditarAsync(usuarioId, usuario.NombreCompleto, usuario.RolId, usuario.PasswordHash);

        await _bitacora.RegistrarAsync("cambio_contrasena", usuarioId, "Contrasena cambiada por el usuario.");
    }

    public async Task LogoutAsync(HttpContext contexto)
    {
        var usuarioId = (int?)null;
        var jtiTexto = contexto.User?.FindFirstValue("jti");
        var expiracion = contexto.User?.FindFirstValue("exp");

        if (int.TryParse(contexto.User?.FindFirstValue("usuario_id"), out var id))
            usuarioId = id;

        if (Guid.TryParse(jtiTexto, out var jti))
        {
            var expiraUtc = DateTime.UtcNow.AddMinutes(5);
            if (long.TryParse(expiracion, out var expUnix))
                expiraUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
            await _usuarios.RevocarSesionAsync(jti, expiraUtc);
        }

        await _bitacora.RegistrarAsync("logout", usuarioId, "Sesion cerrada.");
    }

    private static string Clave(string identificador, HttpContext contexto) =>
        $"{identificador}|{contexto.Connection.RemoteIpAddress?.ToString() ?? "local"}";
}
