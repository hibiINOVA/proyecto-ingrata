using System.Text;
using Ingrata.Api;
using Ingrata.Api.Modules.Auth;
using Ingrata.Api.Modules.Catalog;
using Ingrata.Api.Modules.Dashboard;
using Ingrata.Api.Modules.Movements;
using Ingrata.Api.Shared.Bitacora;
using Ingrata.Api.Shared.Concurrencia;
using Ingrata.Api.Shared.Datos;
using Ingrata.Api.Shared.Errores;
using Ingrata.Api.Shared.Opciones;
using Ingrata.Api.Shared.OpenApi;
using Ingrata.Api.Shared.Seguridad;
using Ingrata.Api.Shared.Tiempo;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

var builder = WebApplication.CreateBuilder(args);

// Modo de generacion del contrato OpenAPI sin tocar la base de datos:
//   dotnet run --project src/Ingrata.Api -- --dump-openapi ../../docs/openapi.json
var argumentos = args.ToList();
var indiceDump = argumentos.IndexOf("--dump-openapi");
var rutaDump = indiceDump >= 0 && indiceDump + 1 < argumentos.Count
    ? argumentos[indiceDump + 1]
    : null;
var modoDump = rutaDump is not null;

var cadenaConexion = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(cadenaConexion))
{
    if (!modoDump)
        throw new InvalidOperationException(
            "Falta ConnectionStrings:Default. Definela en variables de entorno (ver .env.example).");

    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:Default"] = "Server=dump;Database=dump;TrustServerCertificate=True"
    });
    cadenaConexion = builder.Configuration.GetConnectionString("Default");
}

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
{
    if (!modoDump)
        throw new InvalidOperationException(
            "Falta Jwt:Key o tiene menos de 32 caracteres. Definelo en variables de entorno (ver .env.example).");

    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Jwt:Key"] = "clave-de-generacion-openapi-0123456789abcdef"
    });
    jwtKey = builder.Configuration["Jwt:Key"];
}

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Seccion));
builder.Services.Configure<AppOptions>(builder.Configuration.GetSection(AppOptions.Seccion));

builder.Services.AddDbContext<IngrataDbContext>(opciones => opciones.UseSqlServer(cadenaConexion));
builder.Services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<IBitacoraService, BitacoraService>();
builder.Services.AddScoped<ITiempoServicio, TiempoServicio>();

builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUsuarioRepositorio, UsuarioRepositorio>();
builder.Services.AddScoped<ICatalogoRepositorio, CatalogoRepositorio>();
builder.Services.AddSingleton<MovimientoFactory>();
builder.Services.AddScoped<IMovimientoRepositorio, MovimientoRepositorio>();
builder.Services.AddScoped<IMovimientoService, MovimientoService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

// Concurrencia y memoria: cola acotada con consumidor unico + contadores atomicos.
builder.Services.AddSingleton<TelemetriaService>();
builder.Services.AddHostedService<TelemetriaWorker>();
builder.Services.AddSingleton<ContadorConcurrencia>();
builder.Services.AddSingleton<IControlIntentosLogin, ControlIntentosLogin>();
builder.Services.AddHostedService<DepuracionIntentosWorker>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(opciones =>
{
    opciones.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "API de Inventario Ingrata",
        Version = "1.0.0",
        Description =
            "API REST de inventario para bodega y barra: autenticacion JWT, catalogo, " +
            "movimientos de almacen, dashboard y bitacora.\n\n" +
            "**Autenticacion:** envie `Authorization: Bearer <token>` obtenido en " +
            "`POST /api/auth/login`. Las contrasenas se almacenan con PBKDF2-SHA256 " +
            "(100.000 iteraciones, sal individual) y el login aplica bloqueo temporal " +
            "tras intentos fallidos (429 LIMITE_ALCANZADO).\n\n" +
            "**Errores:** todo error responde `{ \"codigo\": \"...\", \"mensaje\": \"...\" }` " +
            "con 400 validacion, 401 sin sesion, 403 sin permiso, 404 inexistente, " +
            "409 conflicto y 429 limite de intentos.",
        License = new OpenApiLicense { Name = "Uso academico" }
    });

    var rutaXml = Path.Combine(AppContext.BaseDirectory, "Ingrata.Api.xml");
    if (File.Exists(rutaXml))
        opciones.IncludeXmlComments(rutaXml);

    opciones.CustomSchemaIds(tipo => (tipo.FullName ?? tipo.Name).Replace('+', '.'));

    opciones.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Token JWT devuelto por POST /api/auth/login. Prefijo: Bearer "
    });

    opciones.OperationFilter<FiltroRespuestasError>();
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opciones =>
    {
        opciones.MapInboundClaims = false;
        opciones.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            RoleClaimType = "rol",
            NameClaimType = "nombre"
        };

        opciones.Events = new JwtBearerEvents
        {
            OnTokenValidated = async contexto =>
            {
                var db = contexto.HttpContext.RequestServices.GetRequiredService<IngrataDbContext>();

                var jtiTexto = contexto.Principal?.FindFirst("jti")?.Value;
                if (Guid.TryParse(jtiTexto, out var jti) &&
                    await db.SesionesRevocadas.AnyAsync(s => s.Jti == jti))
                {
                    contexto.Fail("La sesion fue cerrada.");
                    return;
                }

                var tipoToken = contexto.Principal?.FindFirst("tipo")?.Value ?? "access";
                if (tipoToken != "access")
                {
                    contexto.Fail("El token no es un token de acceso valido.");
                    return;
                }

                var usuarioIdTexto = contexto.Principal?.FindFirst("usuario_id")?.Value;
                if (!int.TryParse(usuarioIdTexto, out var usuarioId) ||
                    !await db.Usuarios.AnyAsync(u => u.Id == usuarioId && u.Activo && !u.SesionesRevocadas))
                {
                    contexto.Fail("La cuenta no existe, esta desactivada o sus sesiones fueron revocadas.");
                }
            },
            OnChallenge = async contexto =>
            {
                contexto.HandleResponse();
                await RespuestasError.EscribirJsonAsync(contexto.HttpContext, 401,
                    CodigosError.NoAutenticado, "Se requiere una sesion valida para acceder.");
            },
            OnForbidden = async contexto =>
            {
                await RespuestasError.EscribirJsonAsync(contexto.HttpContext, 403,
                    CodigosError.SinPermiso, "No tiene permisos para realizar esta operacion.");

                var bitacora = contexto.HttpContext.RequestServices.GetRequiredService<IBitacoraService>();
                await bitacora.RegistrarDesdeContextoAsync(contexto.HttpContext, "acceso_rechazado",
                    $"Acceso prohibido a {contexto.Request.Method} {contexto.Request.Path}.");
            }
        };
    });

builder.Services.AddAuthorization();

var origenesPermitidos = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? new[] { "http://localhost:4200" };
builder.Services.AddCors(opciones => opciones.AddPolicy("Frontend", politica => politica
    .WithOrigins(origenesPermitidos)
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
    .WithHeaders("Authorization", "Content-Type")
    .AllowCredentials()));

builder.Services.AddControllers().ConfigureApiBehaviorOptions(opciones =>
{
    opciones.InvalidModelStateResponseFactory = contexto =>
    {
        var errores = contexto.ModelState
            .Where(e => e.Value is { Errors.Count: > 0 })
            .ToDictionary(
                e => e.Key,
                e => e.Value!.Errors
                    .Select(x => string.IsNullOrWhiteSpace(x.ErrorMessage) ? "Valor no valido." : x.ErrorMessage)
                    .ToArray());

        return new BadRequestObjectResult(new
        {
            codigo = CodigosError.Validacion,
            mensaje = "Los datos enviados no son validos.",
            errores
        });
    };
});

var app = builder.Build();

var swaggerHabilitado = builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerHabilitado)
{
    app.UseSwagger(opciones => opciones.RouteTemplate = "openapi/{documentName}.json");
    app.UseSwaggerUI(opciones =>
    {
        opciones.SwaggerEndpoint("/openapi/v1.json", "Inventario Ingrata v1");
        opciones.RoutePrefix = "docs";
        opciones.DocumentTitle = "Inventario Ingrata — API";
        opciones.EnablePersistAuthorization();
        opciones.DisplayRequestDuration();
    });
}

app.MapGet("/health", () => Results.Ok(new { estado = "sano", servicio = "Ingrata.Api" }));

app.UseMiddleware<ManejadorExcepcionesMiddleware>();
app.UseMiddleware<TelemetriaMiddleware>();
app.UseMiddleware<CabecerasSeguridadMiddleware>();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

if (modoDump)
{
    var proveedor = app.Services.GetRequiredService<ISwaggerProvider>();
    var documento = proveedor.GetSwagger("v1");
    using var salida = new StringWriter();
    documento.SerializeAsV3(new Microsoft.OpenApi.Writers.OpenApiJsonWriter(salida));

    var rutaAbsoluta = Path.GetFullPath(rutaDump!);
    Directory.CreateDirectory(Path.GetDirectoryName(rutaAbsoluta)!);
    await File.WriteAllTextAsync(rutaAbsoluta, salida.ToString());
    Console.WriteLine($"Contrato OpenAPI generado: {rutaAbsoluta}");
    return;
}

await SemillaAdminInicial.EjecutarAsync(app.Services);

app.Run();

public partial class Program { }
