using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Ingrata.Tests.Pruebas;

public class CatalogoPruebas : PruebasApiBase
{
    public CatalogoPruebas(IngrataApiFactory fabrica) : base(fabrica) { }

    [Fact(DisplayName = "PT-06: SKU duplicado es rechazado con 409")]
    public async Task PT06_SkuDuplicado()
    {
        var admin = await LoginAdminAsync();
        var sku = SkuUnico();
        await CrearProductoAsync(admin, sku);

        using var cliente = Cliente(admin);
        var marcas = await cliente.GetFromJsonAsync<List<MarcaJson>>("/api/marcas?activo=true");
        var categorias = await cliente.GetFromJsonAsync<List<CategoriaJson>>("/api/categorias?activo=true");

        var respuesta = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku,
            nombre = "Otro producto",
            marcaId = marcas![0].Id,
            categoriaId = categorias![0].Id,
            unidad = "pieza"
        });

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        var error = await LeerErrorAsync(respuesta);
        Assert.Equal("CONFLICTO", error!.Codigo);
    }

    [Fact(DisplayName = "PT-06: SKU y campos obligatorios; 400 sin datos")]
    public async Task PT06_CamposObligatorios()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);

        var respuesta = await cliente.PostAsJsonAsync("/api/productos",
            new { sku = "", nombre = "", marcaId = 0, categoriaId = 0, unidad = "" });

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var error = await LeerErrorAsync(respuesta);
        Assert.Equal("VALIDACION", error!.Codigo);
    }

    [Fact(DisplayName = "PT-07: editar nombre conserva folios; cambiar unidad con historial se rechaza")]
    public async Task PT07_EdicionPreservaHistorial()
    {
        var admin = await LoginAdminAsync();
        var sku = SkuUnico();
        var productoId = await CrearProductoAsync(admin, sku);

        using var cliente = Cliente(admin);
        var entrada = await cliente.PostAsJsonAsync("/api/movimientos/entradas", new
        {
            productoId,
            cantidad = 3,
            proveedor = "Distribuidora",
            referencia = "OC-1"
        });
        Assert.Equal(HttpStatusCode.OK, entrada.StatusCode);
        var movimiento = await entrada.Content.ReadFromJsonAsync<MovimientoResultadoJson>();
        var folio = movimiento!.Folio;

        var productos = await cliente.GetFromJsonAsync<List<ProductoJson>>($"/api/productos?texto={sku}");
        var producto = productos!.Single(p => p.Sku == sku);

        var edicion = await cliente.PutAsJsonAsync($"/api/productos/{producto.Id}", new
        {
            sku,
            nombre = "Producto renombrado",
            marcaId = producto.MarcaId,
            categoriaId = producto.CategoriaId,
            unidad = "pieza"
        });
        Assert.Equal(HttpStatusCode.OK, edicion.StatusCode);

        var historial = await cliente.GetFromJsonAsync<RespuestaPaginadaJson<MovimientoJson>>(
            $"/api/movimientos?productoId={producto.Id}");
        Assert.Contains(historial!.Elementos, m => m.Folio == folio && m.Sku == sku && m.Cantidad == 3);

        var cambioUnidad = await cliente.PutAsJsonAsync($"/api/productos/{producto.Id}", new
        {
            sku,
            nombre = "Producto renombrado",
            marcaId = producto.MarcaId,
            categoriaId = producto.CategoriaId,
            unidad = "caja"
        });
        Assert.Equal(HttpStatusCode.Conflict, cambioUnidad.StatusCode);
        var error = await LeerErrorAsync(cambioUnidad);
        Assert.Equal("MODIFICACION_PROHIBIDA", error!.Codigo);
    }

    [Fact(DisplayName = "HU-05: marca y categoría con nombre duplicado se rechazan")]
    public async Task NombresDuplicados()
    {
        var admin = await LoginAdminAsync();
        var nombre = $"Cerveza {Guid.NewGuid():N}"[..24];

        using var cliente = Cliente(admin);
        var creacion = await cliente.PostAsJsonAsync("/api/marcas", new { nombre });
        Assert.Equal(HttpStatusCode.Created, creacion.StatusCode);

        var duplicada = await cliente.PostAsJsonAsync("/api/marcas", new { nombre });
        Assert.Equal(HttpStatusCode.Conflict, duplicada.StatusCode);

        var categoria = $"Categoria {Guid.NewGuid():N}"[..24];
        var creacionCat = await cliente.PostAsJsonAsync("/api/categorias", new { nombre = categoria });
        Assert.Equal(HttpStatusCode.Created, creacionCat.StatusCode);

        var duplicadaCat = await cliente.PostAsJsonAsync("/api/categorias", new { nombre = categoria });
        Assert.Equal(HttpStatusCode.Conflict, duplicadaCat.StatusCode);
    }

    [Fact(DisplayName = "HU-08: baja lógica; el producto inactivo no acepta movimientos")]
    public async Task BajaLogicaProducto()
    {
        var admin = await LoginAdminAsync();
        var sku = SkuUnico();
        var productoId = await CrearProductoAsync(admin, sku);

        using var cliente = Cliente(admin);
        var patch = await cliente.PatchAsJsonAsync($"/api/productos/{productoId}/estado",
            new { activo = false });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var entrada = await cliente.PostAsJsonAsync("/api/movimientos/entradas", new
        {
            productoId,
            cantidad = 1,
            proveedor = "Distribuidora"
        });
        Assert.Equal(HttpStatusCode.NotFound, entrada.StatusCode);

        var productos = await cliente.GetFromJsonAsync<List<ProductoJson>>("/api/productos?activo=false");
        Assert.Contains(productos!, p => p.Id == productoId && !p.Activo);

        var reactivacion = await cliente.PatchAsJsonAsync($"/api/productos/{productoId}/estado",
            new { activo = true });
        Assert.Equal(HttpStatusCode.OK, reactivacion.StatusCode);

        var entradaPosterior = await cliente.PostAsJsonAsync("/api/movimientos/entradas", new
        {
            productoId,
            cantidad = 1,
            proveedor = "Distribuidora"
        });
        Assert.Equal(HttpStatusCode.OK, entradaPosterior.StatusCode);
    }

    [Fact(DisplayName = "HU-07: búsqueda por texto y filtros de marca/categoría")]
    public async Task BusquedaYFiltros()
    {
        var admin = await LoginAdminAsync();
        var sku = SkuUnico();
        var productoId = await CrearProductoAsync(admin, sku);

        using var cliente = Cliente(admin);
        var porSku = await cliente.GetFromJsonAsync<List<ProductoJson>>($"/api/productos?texto={sku}");
        Assert.Contains(porSku!, p => p.Id == productoId);

        var porNombre = await cliente.GetFromJsonAsync<List<ProductoJson>>(
            "/api/productos?texto=renombrado-no-existe");
        Assert.Empty(porNombre!);

        var productos = await cliente.GetFromJsonAsync<List<ProductoJson>>($"/api/productos?texto={sku}");
        var producto = productos!.Single(p => p.Id == productoId);

        var porMarca = await cliente.GetFromJsonAsync<List<ProductoJson>>(
            $"/api/productos?marcaId={producto.MarcaId}&texto={sku}");
        Assert.Contains(porMarca!, p => p.Id == productoId);

        var porCategoria = await cliente.GetFromJsonAsync<List<ProductoJson>>(
            $"/api/productos?categoriaId={producto.CategoriaId}&texto={sku}");
        Assert.Contains(porCategoria!, p => p.Id == productoId);
    }

    private static readonly JsonSerializerOptions Escritura = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    [Fact(DisplayName = "PB-01: alta sin codigo de barras deja el campo nulo")]
    public async Task PB01_AltaSinCodigo()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var sku = SkuUnico();

        var respuesta = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku,
            nombre = $"Producto {sku}",
            marcaId,
            categoriaId,
            unidad = "pieza"
        });

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var producto = await respuesta.Content.ReadFromJsonAsync<ProductoJson>();
        Assert.Null(producto!.CodigoBarras);
    }

    [Fact(DisplayName = "PB-02: se conservan los ceros iniciales del codigo de barras")]
    public async Task PB02_ConservaCerosIniciales()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var sku = SkuUnico();
        const string codigo = "0000007501234567890";

        var respuesta = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku,
            codigoBarras = codigo,
            nombre = $"Producto {sku}",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var creado = await respuesta.Content.ReadFromJsonAsync<ProductoJson>();
        Assert.Equal(codigo, creado!.CodigoBarras);

        var porId = await cliente.GetFromJsonAsync<ProductoJson>($"/api/productos/{creado.Id}");
        Assert.Equal(codigo, porId!.CodigoBarras);

        var porCodigo = await cliente.GetFromJsonAsync<ProductoJson>(
            $"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(codigo, porCodigo!.CodigoBarras);
        Assert.Equal(creado.Id, porCodigo.Id);
    }

    [Fact(DisplayName = "PB-03: codigo de barras duplicado responde 409 CONFLICTO")]
    public async Task PB03_Duplicado()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        var primera = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto con codigo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.Created, primera.StatusCode);

        var segunda = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Otro producto con el mismo codigo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        var error = await LeerErrorAsync(segunda);
        Assert.Equal("CONFLICTO", error!.Codigo);
    }

    [Fact(DisplayName = "PB-04: codigo duplicado en solicitudes concurrentes responde 409")]
    public async Task PB04_DuplicadoConcurrente()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        var peticiones = Enumerable.Range(0, 4).Select(i => cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = $"Concurrente {i}",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura)).ToArray();

        var respuestas = await Task.WhenAll(peticiones);

        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, respuestas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var conflicto in respuestas.Where(r => r.StatusCode == HttpStatusCode.Conflict))
        {
            var error = await LeerErrorAsync(conflicto);
            Assert.Equal("CONFLICTO", error!.Codigo);
        }
    }

    [Fact(DisplayName = "PB-05: la busqueda exacta devuelve la ficha del producto activo")]
    public async Task PB05_BusquedaExacta()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var sku = SkuUnico();
        var codigo = CodigoUnico();

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku,
            codigoBarras = codigo,
            nombre = "Producto consultado por codigo",
            marcaId,
            categoriaId,
            unidad = "botella"
        }, Escritura);
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var esperado = await creada.Content.ReadFromJsonAsync<ProductoJson>();

        var producto = await cliente.GetFromJsonAsync<ProductoJson>(
            $"/api/productos/codigo-barras/{codigo}");

        Assert.NotNull(producto);
        Assert.Equal(esperado!.Id, producto!.Id);
        Assert.Equal(sku, producto.Sku);
        Assert.Equal(codigo, producto.CodigoBarras);
        Assert.Equal("Producto consultado por codigo", producto.Nombre);
        Assert.Equal("botella", producto.Unidad);
        Assert.True(producto.Activo);
        Assert.Equal(marcaId, producto.MarcaId);
        Assert.Equal(categoriaId, producto.CategoriaId);
    }

    [Fact(DisplayName = "PB-06: codigo desconocido o coincidencia parcial responde 404")]
    public async Task PB06_CodigoDesconocido()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto existente",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);

        var desconocido = await cliente.GetAsync($"/api/productos/codigo-barras/{CodigoUnico()}");
        Assert.Equal(HttpStatusCode.NotFound, desconocido.StatusCode);
        var error = await LeerErrorAsync(desconocido);
        Assert.Equal("NO_ENCONTRADO", error!.Codigo);

        var parcial = await cliente.GetAsync($"/api/productos/codigo-barras/{codigo[..^1]}");
        Assert.Equal(HttpStatusCode.NotFound, parcial.StatusCode);

        var sinAutenticar = await Api.GetAsync($"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(HttpStatusCode.Unauthorized, sinAutenticar.StatusCode);
    }

    [Fact(DisplayName = "PB-07: el producto inactivo no se encuentra por su codigo de barras")]
    public async Task PB07_ProductoInactivo()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto que se dara de baja",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        var producto = await creada.Content.ReadFromJsonAsync<ProductoJson>();

        var antesDeBaja = await cliente.GetAsync($"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(HttpStatusCode.OK, antesDeBaja.StatusCode);

        var baja = await cliente.PatchAsJsonAsync($"/api/productos/{producto!.Id}/estado",
            new { activo = false });
        Assert.Equal(HttpStatusCode.OK, baja.StatusCode);

        var despuesDeBaja = await cliente.GetAsync($"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(HttpStatusCode.NotFound, despuesDeBaja.StatusCode);
        var error = await LeerErrorAsync(despuesDeBaja);
        Assert.Equal("NO_ENCONTRADO", error!.Codigo);
    }

    [Fact(DisplayName = "PB-08: al editar, omitir el campo conserva el codigo de barras")]
    public async Task PB08_EdicionOmiteCodigo()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto a editar",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        var producto = await creada.Content.ReadFromJsonAsync<ProductoJson>();

        var edicion = await cliente.PutAsJsonAsync($"/api/productos/{producto!.Id}", new
        {
            sku = producto.Sku,
            nombre = "Producto editado sin codigo en el cuerpo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        });
        Assert.Equal(HttpStatusCode.OK, edicion.StatusCode);

        var editado = await edicion.Content.ReadFromJsonAsync<ProductoJson>();
        Assert.Equal(codigo, editado!.CodigoBarras);
    }

    [Fact(DisplayName = "PB-09: enviar null o vacio en la edicion elimina el codigo de barras")]
    public async Task PB09_EdicionBorraCodigo()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = CodigoUnico(),
            nombre = "Producto con codigo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        var producto = await creada.Content.ReadFromJsonAsync<ProductoJson>();
        Assert.NotNull(producto!.CodigoBarras);

        var porNulo = await cliente.PutAsJsonAsync($"/api/productos/{producto.Id}", new
        {
            sku = producto.Sku,
            codigoBarras = (string?)null,
            nombre = "Producto editado",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.OK, porNulo.StatusCode);
        Assert.Null((await porNulo.Content.ReadFromJsonAsync<ProductoJson>())!.CodigoBarras);

        var reasignado = await cliente.PutAsJsonAsync($"/api/productos/{producto.Id}", new
        {
            sku = producto.Sku,
            codigoBarras = "  7509876543210  ",
            nombre = "Producto editado",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.OK, reasignado.StatusCode);
        Assert.Equal("7509876543210",
            (await reasignado.Content.ReadFromJsonAsync<ProductoJson>())!.CodigoBarras);

        var porVacio = await cliente.PutAsJsonAsync($"/api/productos/{producto.Id}", new
        {
            sku = producto.Sku,
            codigoBarras = "",
            nombre = "Producto editado",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.OK, porVacio.StatusCode);
        Assert.Null((await porVacio.Content.ReadFromJsonAsync<ProductoJson>())!.CodigoBarras);
    }

    [Fact(DisplayName = "PB-10: el codigo de barras duplicado en edicion responde 409")]
    public async Task PB10_EdicionDuplicado()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var codigo = CodigoUnico();

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto titular del codigo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);

        var otroId = await CrearProductoAsync(admin);

        var edicion = await cliente.PutAsJsonAsync($"/api/productos/{otroId}", new
        {
            sku = SkuUnico(),
            codigoBarras = codigo,
            nombre = "Producto que intenta robar el codigo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);

        Assert.Equal(HttpStatusCode.Conflict, edicion.StatusCode);
        var error = await LeerErrorAsync(edicion);
        Assert.Equal("CONFLICTO", error!.Codigo);
    }

    [Fact(DisplayName = "PB-11: el codigo de barras supera la longitud maxima y responde 400")]
    public async Task PB11_LongitudMaxima()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);

        var respuesta = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku = SkuUnico(),
            codigoBarras = new string('9', 51),
            nombre = "Producto con codigo largo",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var error = await LeerErrorAsync(respuesta);
        Assert.Equal("VALIDACION", error!.Codigo);
    }

    [Fact(DisplayName = "PB-12: el esquema se actualiza sobre una base con catalogo existente")]
    public async Task PB12_EsquemaSobreCatalogoExistente()
    {
        var admin = await LoginAdminAsync();
        using var cliente = Cliente(admin);
        var (marcaId, categoriaId) = await ReferenciasAsync(cliente);
        var sku = SkuUnico();
        var codigo = CodigoUnico();

        var creada = await cliente.PostAsJsonAsync("/api/productos", new
        {
            sku,
            codigoBarras = codigo,
            nombre = "Producto previo a la actualizacion",
            marcaId,
            categoriaId,
            unidad = "pieza"
        }, Escritura);
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var producto = await creada.Content.ReadFromJsonAsync<ProductoJson>();

        await ReejecutarScriptEsquemaAsync();

        var productos = await cliente.GetFromJsonAsync<List<ProductoJson>>($"/api/productos?texto={sku}");
        Assert.Contains(productos!, p => p.Id == producto!.Id && p.CodigoBarras == codigo);

        var porCodigo = await cliente.GetFromJsonAsync<ProductoJson>(
            $"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(producto!.Id, porCodigo!.Id);

        var sinCodigo = await cliente.GetFromJsonAsync<List<ProductoJson>>("/api/productos?activo=true");
        Assert.Contains(sinCodigo!, p => p.CodigoBarras == null);
    }

    private static string CodigoUnico() => $"750{Guid.NewGuid():N}"[..15];

    private static async Task<(int MarcaId, int CategoriaId)> ReferenciasAsync(HttpClient cliente)
    {
        var marcas = await cliente.GetFromJsonAsync<List<MarcaJson>>("/api/marcas?activo=true");
        var categorias = await cliente.GetFromJsonAsync<List<CategoriaJson>>("/api/categorias?activo=true");
        Assert.NotEmpty(marcas!);
        Assert.NotEmpty(categorias!);
        return (marcas![0].Id, categorias![0].Id);
    }

    private async Task ReejecutarScriptEsquemaAsync()
    {
        var contenido = await File.ReadAllTextAsync(BuscarScriptEsquema());
        var lotes = Regex.Split(contenido, @"^\s*GO\s*;?\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

        await using var conexion = new SqlConnection(Fabrica.CadenaConexionIngrata);
        await conexion.OpenAsync();

        foreach (var lote in lotes)
        {
            if (string.IsNullOrWhiteSpace(lote))
                continue;
            await using var comando = new SqlCommand(lote, conexion);
            await comando.ExecuteNonQueryAsync();
        }
    }

    private static string BuscarScriptEsquema()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null)
        {
            var carpetaDb = Path.Combine(directorio.FullName, "db");
            var archivo = Path.Combine(carpetaDb, "001_schema.sql");
            if (Directory.Exists(carpetaDb) && File.Exists(archivo))
                return archivo;
            directorio = directorio.Parent;
        }
        throw new InvalidOperationException("No se encontro db/001_schema.sql.");
    }
}
