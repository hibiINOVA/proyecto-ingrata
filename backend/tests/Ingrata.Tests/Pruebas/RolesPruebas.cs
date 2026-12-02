using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Ingrata.Tests.Pruebas;

public class RolesPruebas : PruebasApiBase
{
    public RolesPruebas(IngrataApiFactory fabrica) : base(fabrica) { }

    [Fact(DisplayName = "PR-01: el seed idempotente incorpora Barra y Socio sin alterar cuentas existentes")]
    public async Task PR01_SeedIdempotente()
    {
        var admin = await LoginAdminAsync();
        var (almacenista, identificadorAlm) = await CrearAlmacenistaAsync(admin);

        await EjecutarSeedAsync();

        var roles = await ConsultarRolesAsync();
        Assert.Contains((byte)1, roles);
        Assert.Contains((byte)2, roles);
        Assert.Contains((byte)3, roles);
        Assert.Contains((byte)4, roles);

        using var adminCliente = Cliente(admin);
        var usuarios = await adminCliente.GetFromJsonAsync<List<UsuarioJson>>("/api/usuarios");
        var alm = usuarios!.Single(u => u.Identificador == identificadorAlm);
        Assert.Equal(2, alm.RolId);
        Assert.Equal("Almacenista", alm.Rol);
        Assert.True(alm.Activo);
        Assert.Equal(1, usuarios!.Single(u => u.Identificador == IngrataApiFactory.AdminId).RolId);

        using var clienteAlm = Cliente(almacenista);
        var productos = await clienteAlm.GetAsync("/api/productos");
        Assert.Equal(HttpStatusCode.OK, productos.StatusCode);
    }

    [Fact(DisplayName = "PR-02: el administrador asigna los roles Barra y Socio")]
    public async Task PR02_AdminAsignaRoles()
    {
        var admin = await LoginAdminAsync();

        var (barra, identificadorBarra, passwordBarra) = await CrearUsuarioRolAsync(admin, 3, "barra");
        var (socio, identificadorSocio, passwordSocio) = await CrearUsuarioRolAsync(admin, 4, "socio");
        Assert.False(string.IsNullOrWhiteSpace(barra));
        Assert.False(string.IsNullOrWhiteSpace(socio));

        Assert.Equal("Barra", await RolEnLoginAsync(identificadorBarra, passwordBarra));
        Assert.Equal("Socio", await RolEnLoginAsync(identificadorSocio, passwordSocio));

        using var adminCliente = Cliente(admin);
        var usuarios = await adminCliente.GetFromJsonAsync<List<UsuarioJson>>("/api/usuarios");
        Assert.Equal("Barra", usuarios!.Single(u => u.Identificador == identificadorBarra).Rol);
        Assert.Equal("Socio", usuarios!.Single(u => u.Identificador == identificadorSocio).Rol);
    }

    [Fact(DisplayName = "PR-03: Barra consulta productos activos y busca por codigo de barras")]
    public async Task PR03_BarraConsultaProductos()
    {
        var admin = await LoginAdminAsync();
        var codigo = $"750{Guid.NewGuid():N}"[..13];
        await CrearProductoConCodigoAsync(admin, codigo);

        var (barra, _, _) = await CrearUsuarioRolAsync(admin, 3, "barra");
        using var cliente = Cliente(barra);

        var lista = await cliente.GetAsync("/api/productos");
        Assert.Equal(HttpStatusCode.OK, lista.StatusCode);

        var porCodigo = await cliente.GetAsync($"/api/productos/codigo-barras/{codigo}");
        Assert.Equal(HttpStatusCode.OK, porCodigo.StatusCode);
        var producto = await porCodigo.Content.ReadFromJsonAsync<ProductoJson>();
        Assert.NotNull(producto);
        Assert.Equal(codigo, producto!.CodigoBarras);
    }

    [Fact(DisplayName = "PR-04: Socio consulta el dashboard de existencias y el historial general")]
    public async Task PR04_SocioConsultaDashboardEHistorial()
    {
        var admin = await LoginAdminAsync();
        var productoId = await CrearProductoAsync(admin);
        using var adminCliente = Cliente(admin);
        var entrada = await adminCliente.PostAsJsonAsync("/api/movimientos/entradas",
            new { productoId, cantidad = 3, proveedor = "Distribuidora Norte", referencia = "OC-PR04" });
        Assert.Equal(HttpStatusCode.OK, entrada.StatusCode);

        var (socio, _, _) = await CrearUsuarioRolAsync(admin, 4, "socio");
        using var cliente = Cliente(socio);

        var dashboard = await cliente.GetAsync("/api/dashboard");
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);

        var historial = await cliente.GetAsync("/api/movimientos");
        Assert.Equal(HttpStatusCode.OK, historial.StatusCode);
        var pagina = await historial.Content.ReadFromJsonAsync<RespuestaPaginadaJson<MovimientoJson>>();
        Assert.NotNull(pagina);
        Assert.Contains(pagina!.Elementos, m => m.ProductoId == productoId);
    }

    [Fact(DisplayName = "PR-05: Barra y Socio reciben 403 al registrar entradas, entregas, mermas o anulaciones")]
    public async Task PR05_BarraSocio403Movimientos()
    {
        var admin = await LoginAdminAsync();
        var (barra, _, _) = await CrearUsuarioRolAsync(admin, 3, "barra");
        var (socio, _, _) = await CrearUsuarioRolAsync(admin, 4, "socio");

        foreach (var token in new[] { barra, socio })
        {
            using var cliente = Cliente(token);
            foreach (var ruta in new[] { "/api/movimientos/entradas", "/api/movimientos/entregas", "/api/movimientos/mermas" })
            {
                var respuesta = await cliente.PostAsJsonAsync(ruta,
                    new { productoId = 1, cantidad = 1, proveedor = "p", destino = "d", motivo = "m" });
                Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
                var error = await LeerErrorAsync(respuesta);
                Assert.Equal("SIN_PERMISO", error!.Codigo);
            }

            var anulacion = await cliente.PostAsJsonAsync("/api/movimientos/1/anulacion", new { motivo = "prueba" });
            Assert.Equal(HttpStatusCode.Forbidden, anulacion.StatusCode);
            var errorAnulacion = await LeerErrorAsync(anulacion);
            Assert.Equal("SIN_PERMISO", errorAnulacion!.Codigo);
        }
    }

    [Fact(DisplayName = "PR-06: Barra y Socio reciben 403 al modificar catalogo o usuarios")]
    public async Task PR06_BarraSocio403CatalogoYUsuarios()
    {
        var admin = await LoginAdminAsync();
        var productoId = await CrearProductoAsync(admin);
        var (barra, _, _) = await CrearUsuarioRolAsync(admin, 3, "barra");
        var (socio, _, _) = await CrearUsuarioRolAsync(admin, 4, "socio");

        foreach (var token in new[] { barra, socio })
        {
            using var cliente = Cliente(token);

            var altaProducto = await cliente.PostAsJsonAsync("/api/productos", new
            {
                sku = SkuUnico(), nombre = "Producto no autorizado", marcaId = 1, categoriaId = 1, unidad = "pieza"
            });
            Assert.Equal(HttpStatusCode.Forbidden, altaProducto.StatusCode);

            var edicionProducto = await cliente.PutAsJsonAsync($"/api/productos/{productoId}",
                new { nombre = "Nombre no autorizado" });
            Assert.Equal(HttpStatusCode.Forbidden, edicionProducto.StatusCode);

            var marca = await cliente.PostAsJsonAsync("/api/marcas", new { nombre = $"Marca-{Guid.NewGuid():N}"[..20] });
            Assert.Equal(HttpStatusCode.Forbidden, marca.StatusCode);

            var altaUsuario = await cliente.PostAsJsonAsync("/api/usuarios", new
            {
                identificador = $"rol-{Guid.NewGuid():N}"[..14],
                nombreCompleto = "Usuario no autorizado",
                password = "NoAuth12345!",
                rolId = 2
            });
            Assert.Equal(HttpStatusCode.Forbidden, altaUsuario.StatusCode);

            var listaUsuarios = await cliente.GetAsync("/api/usuarios");
            Assert.Equal(HttpStatusCode.Forbidden, listaUsuarios.StatusCode);

            var estado = await cliente.PatchAsJsonAsync("/api/usuarios/1/estado", new { activo = false });
            Assert.Equal(HttpStatusCode.Forbidden, estado.StatusCode);
        }
    }

    [Fact(DisplayName = "PR-07: el Almacenista conserva el registro de movimientos con el nuevo esquema de roles")]
    public async Task PR07_AlmacenistaSigueRegistrando()
    {
        var admin = await LoginAdminAsync();
        var productoId = await CrearProductoAsync(admin);
        var (almacenista, _) = await CrearAlmacenistaAsync(admin);

        using var cliente = Cliente(almacenista);
        var entrada = await cliente.PostAsJsonAsync("/api/movimientos/entradas",
            new { productoId, cantidad = 4, proveedor = "Distribuidora Sur", referencia = "OC-PR07" });
        Assert.Equal(HttpStatusCode.OK, entrada.StatusCode);

        var merma = await cliente.PostAsJsonAsync("/api/movimientos/mermas",
            new { productoId, cantidad = 1, motivo = "Botella rota" });
        Assert.Equal(HttpStatusCode.OK, merma.StatusCode);

        var usuarios = await cliente.GetAsync("/api/usuarios");
        Assert.Equal(HttpStatusCode.Forbidden, usuarios.StatusCode);
    }

    private async Task<(string Token, string Identificador, string Password)> CrearUsuarioRolAsync(
        string adminToken, byte rolId, string etiqueta)
    {
        var identificador = $"{etiqueta[..3]}-{Guid.NewGuid():N}"[..20];
        var password = $"{etiqueta}12345!";

        using var cliente = Cliente(adminToken);
        var respuesta = await cliente.PostAsJsonAsync("/api/usuarios", new
        {
            identificador,
            nombreCompleto = $"Usuario {etiqueta} de pruebas",
            password,
            rolId
        });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);

        var token = await LoginAsync(identificador, password);
        return (token, identificador, password);
    }

    private async Task<string> RolEnLoginAsync(string identificador, string password)
    {
        using var cliente = Cliente();
        var respuesta = await cliente.PostAsJsonAsync("/api/auth/login", new { identificador, password });
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<LoginResponseJson>();
        Assert.NotNull(cuerpo);
        return cuerpo!.Usuario.Rol;
    }

    private async Task<int> CrearProductoConCodigoAsync(string adminToken, string codigo)
    {
        using var admin = Cliente(adminToken);
        var marcas = await admin.GetFromJsonAsync<List<MarcaJson>>("/api/marcas?activo=true");
        var categorias = await admin.GetFromJsonAsync<List<CategoriaJson>>("/api/categorias?activo=true");
        Assert.NotEmpty(marcas!);
        Assert.NotEmpty(categorias!);

        var sku = SkuUnico();
        var respuesta = await admin.PostAsJsonAsync("/api/productos", new
        {
            sku,
            nombre = $"Producto {sku}",
            marcaId = marcas![0].Id,
            categoriaId = categorias![0].Id,
            unidad = "botella",
            codigoBarras = codigo
        });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var producto = await respuesta.Content.ReadFromJsonAsync<ProductoJson>();
        return producto!.Id;
    }

    private async Task EjecutarSeedAsync()
    {
        var archivo = BuscarArchivoSeed();
        var contenido = await File.ReadAllTextAsync(archivo);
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

    private static string BuscarArchivoSeed()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null)
        {
            var carpetaDb = Path.Combine(directorio.FullName, "db");
            var archivo = Path.Combine(carpetaDb, "004_seed.sql");
            if (File.Exists(archivo))
                return archivo;
            directorio = directorio.Parent;
        }
        throw new InvalidOperationException("No se encontró db/004_seed.sql.");
    }

    private async Task<List<byte>> ConsultarRolesAsync()
    {
        await using var conexion = new SqlConnection(Fabrica.CadenaConexionIngrata);
        await conexion.OpenAsync();
        await using var comando = new SqlCommand("SELECT Id FROM dbo.Rol", conexion);
        await using var lector = await comando.ExecuteReaderAsync();
        var roles = new List<byte>();
        while (await lector.ReadAsync())
            roles.Add(lector.GetByte(0));
        return roles;
    }
}
