using Ingrata.Api.Modules.Catalog.Dtos;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Dtos;
using Ingrata.Api.Shared.Errores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ingrata.Api.Modules.Catalog;

/// <summary>Catalogo de productos: busqueda, alta, edicion y baja logica.</summary>
[ApiController]
[Route("api/productos")]
public class ProductosController : ControllerBase
{
    private readonly ICatalogoRepositorio _catalogo;
    private readonly IBitacoraService _bitacora;

    public ProductosController(ICatalogoRepositorio catalogo, IBitacoraService bitacora)
    {
        _catalogo = catalogo;
        _bitacora = bitacora;
    }

    /// <summary>
    /// Busca productos por texto libre (SKU o nombre), marca, categoria y estado.
    /// Incluye la existencia actual calculada del producto.
    /// </summary>
    [HttpGet]
    [Authorize]
    [ProducesResponseType(typeof(List<ProductoDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<ProductoDto>>> Listar([FromQuery] ProductoFiltros filtros)
    {
        var lista = await _catalogo.ListarProductosAsync(filtros);
        return Ok(lista.Select(Mapear).ToList());
    }

    /// <summary>Devuelve un producto por id, con su existencia actual.</summary>
    /// <response code="404">No existe el producto.</response>
    [HttpGet("{id:int}")]
    [Authorize]
    [ProducesResponseType(typeof(ProductoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductoDto>> PorId(int id)
    {
        var producto = await _catalogo.PorIdProductoAsync(id);
        if (producto is null)
            throw ExcepcionDeNegocio.NoEncontrado("El producto no existe.");
        return Ok(Mapear(producto));
    }

    /// <summary>
    /// Da de alta un producto con SKU unico. Marca y categoria deben existir y estar activas.
    /// </summary>
    /// <response code="201">Producto creado.</response>
    /// <response code="409">Ya existe un producto con ese SKU.</response>
    [HttpPost]
    [Authorize(Roles = "Administrador")]
    [ProducesResponseType(typeof(ProductoDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductoDto>> Alta([FromBody] ProductoRequest solicitud)
    {
        var sku = solicitud.Sku.Trim();
        if (await _catalogo.ExisteSkuAsync(sku))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese SKU.");

        await ValidarRelacionesAsync(solicitud);

        var producto = await _catalogo.AltaProductoAsync(sku, solicitud.Nombre,
            solicitud.MarcaId, solicitud.CategoriaId, solicitud.Unidad);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "catalogo",
            $"Alta de producto '{producto.Sku}'.");

        var creado = await _catalogo.PorIdProductoAsync(producto.Id);
        return Created($"/api/productos/{producto.Id}", Mapear(creado!));
    }

    /// <summary>
    /// Edita datos del producto. La unidad no puede cambiarse si el producto ya tiene
    /// movimientos historicos (409 MODIFICACION_PROHIBIDA).
    /// </summary>
    /// <response code="404">No existe el producto.</response>
    /// <response code="409">SKU duplicado o producto con movimientos que impiden cambiar la unidad.</response>
    [HttpPut("{id:int}")]
    [Authorize(Roles = "Administrador")]
    [ProducesResponseType(typeof(ProductoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductoDto>> Editar(int id, [FromBody] ProductoRequest solicitud)
    {
        var producto = await _catalogo.PorIdProductoAsync(id);
        if (producto is null)
            throw ExcepcionDeNegocio.NoEncontrado("El producto no existe.");

        var sku = solicitud.Sku.Trim();
        if (await _catalogo.ExisteSkuAsync(sku, id))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese SKU.");

        await ValidarRelacionesAsync(solicitud);

        var unidadSolicitada = solicitud.Unidad.Trim();
        if (!string.Equals(producto.Unidad, unidadSolicitada, StringComparison.OrdinalIgnoreCase) &&
            await _catalogo.ProductoTieneMovimientosAsync(id))
            throw new ExcepcionDeNegocio(CodigosError.ModificacionProhibida,
                "El producto ya tiene movimientos: no puede cambiar su unidad. Registre un producto nuevo con otro SKU.",
                409);

        await _catalogo.EditarProductoAsync(id, sku, solicitud.Nombre,
            solicitud.MarcaId, solicitud.CategoriaId, unidadSolicitada);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "catalogo",
            $"Edicion de producto '{sku}'.");

        var editado = await _catalogo.PorIdProductoAsync(id);
        return Ok(Mapear(editado!));
    }

    /// <summary>Activa o desactiva un producto (baja logica; los inactivos no aceptan movimientos).</summary>
    /// <response code="404">No existe el producto.</response>
    [HttpPatch("{id:int}/estado")]
    [Authorize(Roles = "Administrador")]
    [ProducesResponseType(typeof(ProductoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductoDto>> CambiarEstado(int id, [FromBody] CambiarEstadoRequest solicitud)
    {
        var producto = await _catalogo.PorIdProductoAsync(id);
        if (producto is null)
            throw ExcepcionDeNegocio.NoEncontrado("El producto no existe.");

        await _catalogo.CambiarEstadoProductoAsync(id, solicitud.Activo);
        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "catalogo",
            $"{(solicitud.Activo ? "Activacion" : "Desactivacion")} de producto '{producto.Sku}'.");

        var actualizado = await _catalogo.PorIdProductoAsync(id);
        return Ok(Mapear(actualizado!));
    }

    private async Task ValidarRelacionesAsync(ProductoRequest solicitud)
    {
        var errores = new Dictionary<string, string[]>();

        if (await _catalogo.PorIdMarcaAsync(solicitud.MarcaId) is null)
            errores["marcaId"] = new[] { "La marca indicada no existe." };

        if (await _catalogo.PorIdCategoriaAsync(solicitud.CategoriaId) is null)
            errores["categoriaId"] = new[] { "La categoria indicada no existe." };

        if (errores.Count > 0)
            throw ExcepcionDeNegocio.Validacion("Los datos de referencia no son validos.", errores);
    }

    private static ProductoDto Mapear(Shared.Datos.ProductoEntity p) => new()
    {
        Id = p.Id,
        Sku = p.Sku,
        Nombre = p.Nombre,
        MarcaId = p.MarcaId,
        Marca = p.Marca?.Nombre ?? "",
        CategoriaId = p.CategoriaId,
        Categoria = p.Categoria?.Nombre ?? "",
        Unidad = p.Unidad,
        Activo = p.Activo,
        Existencia = p.Saldo?.Existencia ?? 0
    };
}
