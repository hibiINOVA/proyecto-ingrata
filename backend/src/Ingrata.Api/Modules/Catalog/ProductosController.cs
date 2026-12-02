using System.Text.Json;
using Ingrata.Api.Modules.Catalog.Dtos;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Dtos;
using Ingrata.Api.Shared.Errores;
using Ingrata.Api.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ingrata.Api.Modules.Catalog;

[ApiController]
[Route("api/productos")]
[HabilitarBufferBody]
public class ProductosController : ControllerBase
{
    private readonly ICatalogoRepositorio _catalogo;
    private readonly IBitacoraService _bitacora;

    public ProductosController(ICatalogoRepositorio catalogo, IBitacoraService bitacora)
    {
        _catalogo = catalogo;
        _bitacora = bitacora;
    }

    [HttpGet]
    [Authorize]
    public async Task<ActionResult<RespuestaPaginada<ProductoDto>>> Listar([FromQuery] ProductoFiltros filtros)
    {
        var paginado = await _catalogo.ListarProductosAsync(filtros);
        return Ok(new RespuestaPaginada<ProductoDto>
        {
            Pagina = paginado.Pagina,
            Tamano = paginado.Tamano,
            Total = paginado.Total,
            Elementos = paginado.Elementos.Select(Mapear).ToList()
        });
    }

    [HttpGet("{id:int}")]
    [Authorize]
    public async Task<ActionResult<ProductoDto>> PorId(int id)
    {
        var producto = await _catalogo.PorIdProductoAsync(id);
        if (producto is null)
            throw ExcepcionDeNegocio.NoEncontrado("El producto no existe.");
        return Ok(Mapear(producto));
    }

    [HttpGet("codigo-barras/{codigoBarras}")]
    [Authorize]
    public async Task<ActionResult<ProductoDto>> PorCodigoBarras(string codigoBarras)
    {
        var codigo = codigoBarras?.Trim();
        if (string.IsNullOrWhiteSpace(codigo))
            throw ExcepcionDeNegocio.NoEncontrado("No se encontro un producto con ese codigo de barras.");

        var producto = await _catalogo.PorCodigoBarrasAsync(codigo);
        if (producto is null || !producto.Activo)
            throw ExcepcionDeNegocio.NoEncontrado("No se encontro un producto con ese codigo de barras.");

        return Ok(Mapear(producto));
    }

    [HttpPost]
    [Authorize(Roles = "Administrador")]
    public async Task<ActionResult<ProductoDto>> Alta([FromBody] ProductoRequest solicitud)
    {
        var sku = solicitud.Sku.Trim();
        if (await _catalogo.ExisteSkuAsync(sku))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese SKU.");

        if (await _catalogo.ExisteCodigoBarrasAsync(solicitud.CodigoBarras))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese codigo de barras.");

        await ValidarRelacionesAsync(solicitud);

        var producto = await _catalogo.AltaProductoAsync(sku, solicitud.CodigoBarras, solicitud.Nombre,
            solicitud.MarcaId, solicitud.CategoriaId, solicitud.Unidad);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "catalogo",
            $"Alta de producto '{producto.Sku}'.");

        var creado = await _catalogo.PorIdProductoAsync(producto.Id);
        return Created($"/api/productos/{producto.Id}", Mapear(creado!));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Administrador")]
    public async Task<ActionResult<ProductoDto>> Editar(int id, [FromBody] ProductoRequest solicitud)
    {
        var producto = await _catalogo.PorIdProductoAsync(id);
        if (producto is null)
            throw ExcepcionDeNegocio.NoEncontrado("El producto no existe.");

        var codigoEnviado = await TieneCampoEnBodyAsync("codigoBarras");

        var sku = solicitud.Sku.Trim();
        if (await _catalogo.ExisteSkuAsync(sku, id))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese SKU.");

        if (codigoEnviado && await _catalogo.ExisteCodigoBarrasAsync(solicitud.CodigoBarras, id))
            throw ExcepcionDeNegocio.Conflicto("Ya existe un producto con ese codigo de barras.");

        await ValidarRelacionesAsync(solicitud);

        var unidadSolicitada = solicitud.Unidad.Trim();
        if (!string.Equals(producto.Unidad, unidadSolicitada, StringComparison.OrdinalIgnoreCase) &&
            await _catalogo.ProductoTieneMovimientosAsync(id))
            throw new ExcepcionDeNegocio(CodigosError.ModificacionProhibida,
                "El producto ya tiene movimientos: no puede cambiar su unidad. Registre un producto nuevo con otro SKU.",
                409);

        await _catalogo.EditarProductoAsync(id, sku, solicitud.Nombre,
            solicitud.MarcaId, solicitud.CategoriaId, unidadSolicitada,
            solicitud.CodigoBarras, codigoEnviado);

        await _bitacora.RegistrarDesdeContextoAsync(HttpContext, "catalogo",
            $"Edicion de producto '{sku}'.");

        var editado = await _catalogo.PorIdProductoAsync(id);
        return Ok(Mapear(editado!));
    }

    [HttpPatch("{id:int}/estado")]
    [Authorize(Roles = "Administrador")]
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

    private async Task<bool> TieneCampoEnBodyAsync(string nombre)
    {
        if (!Request.Body.CanSeek)
            return false;

        Request.Body.Seek(0, SeekOrigin.Begin);
        using var documento = await JsonDocument.ParseAsync(Request.Body);
        if (documento.RootElement.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var propiedad in documento.RootElement.EnumerateObject())
        {
            if (string.Equals(propiedad.Name, nombre, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static ProductoDto Mapear(Shared.Datos.ProductoEntity p) => new()
    {
        Id = p.Id,
        Sku = p.Sku,
        CodigoBarras = p.CodigoBarras,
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
