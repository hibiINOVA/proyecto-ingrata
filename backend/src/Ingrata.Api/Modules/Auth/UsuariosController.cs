using Ingrata.Api.Modules.Auth.Dtos;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Claims;
using Ingrata.Api.Shared.Datos;
using Ingrata.Api.Shared.Dtos;
using Ingrata.Api.Shared.Errores;
using Ingrata.Api.Shared.Validacion;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ingrata.Api.Modules.Auth;

/// <summary>Gestion de usuarios y roles (solo Administrador).</summary>
[ApiController]
[Route("api/usuarios")]
[Authorize(Roles = "Administrador")]
public class UsuariosController : ControllerBase
{
    private readonly IUsuarioRepositorio _usuarios;
    private readonly IngrataDbContext _db;
    private readonly IBitacoraService _bitacora;

    public UsuariosController(IUsuarioRepositorio usuarios, IngrataDbContext db, IBitacoraService bitacora)
    {
        _usuarios = usuarios;
        _db = db;
        _bitacora = bitacora;
    }

    /// <summary>Lista todos los usuarios con su rol y estado.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<UsuarioDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<UsuarioDto>>> Listar()
    {
        var lista = await _usuarios.ListarAsync();
        return Ok(lista.Select(Mapear).ToList());
    }

    /// <summary>Devuelve un usuario por su identificador interno.</summary>
    /// <response code="404">No existe ningun usuario con ese id.</response>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(UsuarioDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UsuarioDto>> PorId(int id)
    {
        var usuario = await _usuarios.PorIdAsync(id);
        if (usuario is null)
            throw ExcepcionDeNegocio.NoEncontrado("El usuario no existe.");
        return Ok(Mapear(usuario));
    }

    /// <summary>
    /// Crea un usuario. La contrasena se almacena como hash PBKDF2-SHA256 con sal individual
    /// (nunca en claro).
    /// </summary>
    /// <response code="201">Usuario creado.</response>
    /// <response code="409">Ya existe un usuario con ese identificador.</response>
    [HttpPost]
    [ProducesResponseType(typeof(UsuarioDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioDto>> Alta([FromBody] CrearUsuarioRequest solicitud)
    {
        await ValidarRolAsync(solicitud.RolId);

        if (await _usuarios.ExisteIdentificadorAsync(solicitud.Identificador.Trim()))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un usuario con ese identificador.");

        var usuario = await _usuarios.AltaAsync(solicitud.Identificador, solicitud.NombreCompleto,
            PasswordHasher.Hash(solicitud.Password), solicitud.RolId);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "usuarios",
            $"Alta de usuario '{usuario.Identificador}'.");

        return CreatedAtAction(nameof(PorId), new { id = usuario.Id }, Mapear(usuario));
    }

    /// <summary>Actualiza nombre, rol y (opcionalmente) la contrasena del usuario.</summary>
    /// <response code="404">No existe el usuario.</response>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(UsuarioDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UsuarioDto>> Editar(int id, [FromBody] EditarUsuarioRequest solicitud)
    {
        var usuario = await _usuarios.PorIdAsync(id);
        if (usuario is null)
            throw ExcepcionDeNegocio.NoEncontrado("El usuario no existe.");

        await ValidarRolAsync(solicitud.RolId);

        await _usuarios.EditarAsync(id, solicitud.NombreCompleto, solicitud.RolId,
            string.IsNullOrWhiteSpace(solicitud.Password) ? null : PasswordHasher.Hash(solicitud.Password));

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "usuarios",
            $"Edicion de usuario '{usuario.Identificador}'.");

        var actualizado = await _usuarios.PorIdAsync(id);
        return Ok(Mapear(actualizado!));
    }

    /// <summary>Revoca todas las sesiones activas del usuario (fuerza cierre de sesion en todos los dispositivos).</summary>
    /// <response code="404">No existe el usuario.</response>
    /// <response code="409">Intento de revocar sesiones de la cuenta propia.</response>
    [HttpPost("{id:int}/revocar-sesiones")]
    [ProducesResponseType(typeof(UsuarioDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioDto>> RevocarSesiones(int id)
    {
        var usuario = await _usuarios.PorIdAsync(id);
        if (usuario is null)
            throw ExcepcionDeNegocio.NoEncontrado("El usuario no existe.");

        var yoId = HttpContext.User.ObtenerUsuarioId();
        if (id == yoId)
            throw new ExcepcionDeNegocio(CodigosError.DatosInvalidos,
                "No puede revocar sus propias sesiones.", 409);

        usuario.SesionesRevocadas = true;
        await _db.SaveChangesAsync();

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "usuarios",
            $"Revokacion de todas las sesiones de usuario '{usuario.Identificador}'.");

        var actualizado = await _usuarios.PorIdAsync(id);
        return Ok(Mapear(actualizado!));
    }

    /// <summary>Activa o desactiva una cuenta. Protege la cuenta propia y al ultimo administrador.</summary>
    /// <response code="404">No existe el usuario.</response>
    /// <response code="409">Intento de desactivar la cuenta propia o al ultimo administrador.</response>
    [HttpPatch("{id:int}/estado")]
    [ProducesResponseType(typeof(UsuarioDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioDto>> CambiarEstado(int id, [FromBody] CambiarEstadoRequest solicitud)
    {
        var usuario = await _usuarios.PorIdAsync(id);
        if (usuario is null)
            throw ExcepcionDeNegocio.NoEncontrado("El usuario no existe.");

        var yoId = HttpContext.User.ObtenerUsuarioId();

        if (!solicitud.Activo && id == yoId)
            throw new ExcepcionDeNegocio(CodigosError.DatosInvalidos,
                "No puede desactivar su propia cuenta.", 409);

        if (!solicitud.Activo && usuario.RolId == 1 && usuario.Activo &&
            await _usuarios.ContarAdministradoresActivosAsync() <= 1)
            throw new ExcepcionDeNegocio(CodigosError.DatosInvalidos,
                "No es posible desactivar al ultimo administrador activo.", 409);

        await _usuarios.CambiarEstadoAsync(id, solicitud.Activo);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "usuarios",
            $"{(solicitud.Activo ? "Activacion" : "Desactivacion")} de usuario '{usuario.Identificador}'.");

        var actualizado = await _usuarios.PorIdAsync(id);
        return Ok(Mapear(actualizado!));
    }

    private async Task ValidarRolAsync(byte rolId)
    {
        if (!await _db.Roles.AnyAsync(r => r.Id == rolId))
            throw ExcepcionDeNegocio.Validacion("El rol indicado no existe.",
                new Dictionary<string, string[]> { ["rolId"] = new[] { "El rol indicado no existe." } });
    }

    private static UsuarioDto Mapear(UsuarioEntity u) => new()
    {
        Id = u.Id,
        Identificador = u.Identificador,
        NombreCompleto = u.NombreCompleto,
        RolId = u.RolId,
        Rol = u.Rol?.Nombre ?? "",
        Activo = u.Activo,
        SesionesRevocadas = u.SesionesRevocadas,
        CreadoUtc = DateTime.SpecifyKind(u.CreadoUtc, DateTimeKind.Utc)
    };
}
