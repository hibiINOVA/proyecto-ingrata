# Documentación técnica de las tareas de arquitectura de API, autenticación y concurrencia

> **Nota de preparación (insumo para pulir; eliminar al entregar).**
> Borrador en Markdown con el contenido, las citas y las referencias en **APA 7.ª edición**. Al pasar a limpio:
>
> - `#` → título del trabajo: centrado, en negrita, sin numerar (interlineado doble).
> - `##` → encabezado Nivel 1: centrado, negrita, en mayúsculas de título.
> - `###` → encabezado Nivel 2: alineado a la izquierda, negrita.
> - `####` → encabezado Nivel 3: alineado a la izquierda, negrita cursiva.
> - Texto en interlineado doble, márgenes de 2.54 cm, fuente 12 pt (Times New Roman) y **sangría francesa de 1.27 cm** en las referencias.
> - Tablas: etiqueta «Tabla N» en negrita cursiva y título en cursiva *arriba*, sin líneas verticales, nota debajo que inicia con «Nota.».
> - El bloque *Resumen* va en un solo párrafo, sin citas ni referencias (150 a 250 palabras), y se cierra con *Palabras clave*.
> - Verificar que cada cita entre paréntesis tenga su entrada en *Referencias* y viceversa.

**Autoría:** [Nombre completo del/de la estudiante]
**Institución:** [Nombre de la institución] · **Curso:** [Asignatura] · **Docente:** [Nombre]
**Fecha:** 8 de noviembre de 2026
**Formato:** APA 7.ª edición (American Psychological Association, 2020)
**Proyecto:** Inventario Ingrata (repositorio con backend .NET 8, frontend Angular 19 y SQL Server 2022)

---

## Resumen

Este documento reúne la evidencia de las tres tareas evaluadas del proyecto Inventario Ingrata. En arquitectura de API se expuso el contrato completo del servicio en OpenAPI 3.0.1 con Swagger UI y se añadió una colección de Postman generada desde ese contrato, ejecutable de forma reproducible con Newman. En autenticación y seguridad de datos se describió la emisión de tokens JWT firmados con HMAC-SHA256 y con revocación por identificador único, el almacenamiento de contraseñas mediante PBKDF2 con sal individual y parámetros autocontenidos, el control de acceso por roles y tres defensas adicionales: bloqueo de intentos fallidos, cabeceras de seguridad HTTP y omisión de caché en rutas sensibles. En gestión de memoria y concurrencia se expuso una demostración verificable de dos fases en la que se contrasta el uso sin límite de simultaneidad contra una versión acotada, respaldada por colas de capacidad fija con un único consumidor, contadores atómicos y depuración periódica del estado en memoria. La verificación corresponde a la totalidad de las pruebas automatizadas de integración en verde y a la ejecución exitosa de la colección de Postman contra el servicio local.

*Palabras clave:* API REST; OpenAPI; Swagger; JWT; hashing; concurrencia; telemetría.

---

## 1. Arquitectura de API y documentación

### 1.1 Línea base obligatoria: repositorio funcional y contratos documentados con Swagger / OpenAPI

El proyecto se entrega en un repositorio versionado con Git que contiene el backend funcional sobre .NET 8 (Microsoft, 2023) y los scripts de base de datos idempotentes de SQL Server 2022 (Microsoft, 2022), ambos orquestados con Docker Compose (Docker, Inc., n.d.); la API describe recursos siguiendo el estilo arquitectónico de transferencia de estado representacional propuesto por Fielding (2000). La documentación del contrato se produce con Swashbuckle.AspNetCore (Morris, 2024) y expresa el estándar OpenAPI (OpenAPI Initiative, n.d.); la UI interactiva correspondiente a Swagger se sirve desde la aplicación (SmartBear Software, n.d.). El cliente web asociado corre en Angular 19 (Google, 2024).

Los artefactos entregados son:

- **Swagger UI** en `http://localhost:8090/docs`, con soporte de autorización persistente por esquema `Bearer`.
- **Contrato machine-readable** en `http://localhost:8090/openapi/v1.json`, en formato OpenAPI 3.0.1.
- **Copia versionada** del contrato en `docs/openapi.json`, regenerable sin tocar la base de datos con el modo `--dump-openapi` (`dotnet run --project src/Ingrata.Api -- --dump-openapi ../../docs/openapi.json`).
- **Superficie documentada:** 24 rutas y 30 operaciones; 28 de ellas declaran el esquema de seguridad `Bearer` y 2 (`POST /api/auth/login` y `GET /health`) son anónimas.

El contrato se deriva del código mediante comentarios XML (compilación con `GenerateDocumentationFile`) y atributos `[ProducesResponseType]`, y se enriquece con el filtro `Shared/OpenApi/FiltroRespuestasError.cs`, que agrega a cada operación su `summary` por recurso, la seguridad `Bearer` (salvo `[AllowAnonymous]`) y las respuestas de error normalizadas `400`, `401`, `403`, `404`, `409` y `429`. De este modo, la documentación no se desincroniza del código: quien modifica un controlador actualiza el contrato al regenerarlo (Morris, 2024).

**Tabla 1**

*Evidencias de la línea base de arquitectura de API y documentación*

| Evidencia | Ubicación | Verificación |
| --- | --- | --- |
| Backend funcional con Docker Compose (API + SQL Server 2022) | `docker-compose.yml`, `backend/src/Ingrata.Api` | `docker compose up -d api` |
| Contrato OpenAPI 3.0.1 (24 rutas / 30 operaciones) | `docs/openapi.json` | `GET /openapi/v1.json` |
| Swagger UI interactiva | `http://localhost:8090/docs` | `GET /docs/index.html` |
| Generación desde código | `Program.cs` (`AddSwaggerGen` + `IncludeXmlComments`) | `--dump-openapi` |
| Filtro de respuestas y seguridad en el contrato | `Shared/OpenApi/FiltroRespuestasError.cs` | pruebas `API-01` a `API-05` |

*Nota.* Los identificadores de prueba se detallan en la sección 4 de este documento.

### 1.2 Extensiones válidas: colección de Postman con ejecución vía Newman

Como extensión de la línea base se incorporó una **colección de Postman** generada de forma determinista desde el propio contrato OpenAPI y versionada en el repositorio (Postman, n.d.):

- `docs/postman/InventarioIngrata.postman_collection.json`: 30 peticiones organizadas en 8 carpetas numeradas (`01 Autenticacion` … `99 Cierre de sesion`), una por operación del contrato, cada una con una prueba `pm.test` que afirma el código 2xx documentado.
- `docs/postman/InventarioIngrata.postman_environment.json`: variables `base_url`, `admin_identificador` y `admin_password` (secreta y vacía por defecto, de modo que no se versionan credenciales).
- `docs/postman/generar_coleccion.py`: regenerador sin dependencias externas de la biblioteca estándar; una misma entrada produce idénticos bytes de salida.

El flujo de sesión de la colección es autónomo: la prueba de `POST /api/auth/login` almacena el JWT en la variable de colección `{{jwt_token}}` y las 28 peticiones protegidas lo envían en la cabecera `Authorization: Bearer {{jwt_token}}`. `logout` se ubica deliberadamente en la última carpeta porque revoca el token (sección 2.2).

La colección se ejecuta de forma reproducible desde la línea de comandos con Newman (Postman, n.d.):

```bash
npx newman run docs/postman/InventarioIngrata.postman_collection.json \
  --environment docs/postman/InventarioIngrata.postman_environment.json \
  --env-var admin_password="$BOOTSTRAP_ADMIN_PASSWORD" \
  --folder "01 Autenticacion" --folder "05 Consultas" --folder "06 Salud" \
  --folder "07 Concurrencia" --folder "99 Cierre de sesion (revoca el token)"
```

Última ejecución contra el stack local: **7 peticiones, 7 aserciones, 0 fallos**.

### 1.3 Extensiones disponibles y no adoptadas

De las alternativas señaladas en el enunciado se adoptó la vía de colecciones de Postman/Newman. Quedan explícitamente **no adoptadas** en esta entrega:

- **Redoc y Prism** (Redocly, n.d.): la documentación de solo lectura puede servirse a partir de `docs/openapi.json`; no se incluyó porque Swagger UI ya cubre el supuesto con exploración y autorización interactiva.
- **GraphQL (GraphiQL/Playground), gRPC (archivos `.proto`) y generación de código**: requieren modelar de nuevo los recursos o introducir un segundo transporte; el contrato OpenAPI ya habilita generación de clientes con herramientas equivalentes (OpenAPI Initiative, n.d.).

---

## 2. Autenticación, autorización y seguridad de datos

### 2.1 Línea base obligatoria: JWT (o OAuth2) y hashing seguro de contraseñas

**Autenticación con JWT.** `POST /api/auth/login` emite un JSON Web Token firmado con **HMAC-SHA256** conforme a JSON Web Signature y a JSON Web Token (Jones et al., 2015a, 2015b). La clave simétrica exige 32 caracteres o más y proviene exclusivamente de la variable de entorno `Jwt:Key`; si no está definida, la emisión falla en lugar de degradar la seguridad (`JwtTokenService.cs`). Los parámetros configurados son `Jwt:Issuer`, `Jwt:Audience` y `Jwt:ExpireMinutes = 30`, y el token incluye los claims `jti`, `usuario_id`, `identificador`, `nombre`, `rol`, `sub` y `unique_name`. El middleware de autenticación `Bearer` de ASP.NET Core valida firma, emisor, audiencia y caducidad (Microsoft, n.d.-b; Microsoft, n.d.-c).

**Autorización.** Sobre la identidad autenticada se aplica control de acceso basado en roles con 14 atributos `[Authorize(Roles = "Administrador")]` repartidos en los módulos de usuarios, catálogo, movimientos (anulación), bitácora, telemetría y demo de concurrencia; el esquema de roles se siembra en `db/004_seed.sql` (`Administrador`, `Almacenista`).

**Almacenamiento de contraseñas.** No se guardan contraseñas ni sus equivalencias reversibles: se usa **PBKDF2-HMAC-SHA256** (`Shared/Validacion/PasswordHasher.cs`), un derivador de claves normalizado por el NIST para aplicaciones de almacenamiento (National Institute of Standards and Technology [NIST], 2010). Parámetros efectivos:

| Parámetro | Valor en el proyecto |
| --- | --- |
| Algoritmo | PBKDF2 con HMAC-SHA256 (`Rfc2898DeriveBytes.Pbkdf2`) |
| Iteraciones | 100 000 |
| Sal | 16 bytes aleatorios por usuario (`RandomNumberGenerator`) |
| Clave derivada | 32 bytes |
| Almacenamiento | `PBKDF2|<iteraciones>|<sal>|<clave>` (parámetros junto al hash) |
| Comparación | `CryptographicOperations.FixedTimeEquals` (comparación de tiempo constante) |

Almacenar las iteraciones junto al hash permite elevar el costo en el futuro sin romper las contraseñas existentes, criterio alineado con las guías de OWASP Foundation (n.d.) y con NIST (2025), que exige sal con al menos 32 bits, hash y verificación de todo el valor.

**Consideración declarada.** OWASP (n.d.) recomienda hoy 600 000 iteraciones para PBKDF2-HMAC-SHA256; el proyecto opera con 100 000 por razón de costo de validación en el entorno de pruebas. El formato autocontenido descrito arriba hace que el incremento sea una configuración y un re-hasheo en el siguiente inicio de sesión, no una migración destructiva (OWASP Foundation, n.d.).

### 2.2 Extensiones implementadas: revocación, bloqueo de fuerza bruta y cabeceras de seguridad

Más allá de la línea base se implementaron controles adicionales verificables:

- **Revocación de sesiones.** Cada token nace con un `jti` distinto; `POST /api/auth/logout` persiste ese identificador con su fecha de vencimiento y el middleware lo invalida antes de la autorización, de modo que cerrar sesión surte efecto inmediato aunque el JWT siga siendo criptográficamente válido.
- **Bloqueo por fuerza bruta.** El controlador de intentos (`Shared/Seguridad/ControlIntentosLogin.cs`) acumula los fallos por *identificador + dirección IP* en una `ConcurrentDictionary` con estado de **vencimiento absoluto** y responde `429 LIMITE_ALCANZADO` después de 5 intentos fallidos en una ventana de 5 minutos, **antes** de consultar la base de datos. El diccionario está acotado a 20 000 entradas y un servicio en segundo plano (`DepuracionIntentosWorker.cs`) depura el estado caducado cada 60 segundos, de modo que el ataque no convierta la defensa en una fuga de memoria.
- **Cabeceras de seguridad HTTP.** `CabecerasSeguridadMiddleware.cs` añade `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy` y las cabeceras `Cross-Origin-*`, además de `Cache-Control: no-store` en las rutas de autenticación y usuarios.

**Tabla 2**

*Evidencias de autenticación, autorización y seguridad de datos*

| Evidencia | Ubicación | Verificación |
| --- | --- | --- |
| JWT HMAC-SHA256, 30 min, claims `jti`/`rol` | `Modules/Auth/JwtTokenService.cs`, `appsettings.json` | prueba `PT-01` |
| Revocación por `jti` en logout | `AuthService.LogoutAsync` → `RevocarSesionAsync` | prueba `PT-02` (logout) |
| PBKDF2-HMAC-SHA256 con sal por usuario | `Shared/Validacion/PasswordHasher.cs` | pruebas `PT-01`, `PT-02` |
| Bloqueo `429 LIMITE_ALCANZADO` (5 fallos / 5 min) | `Shared/Seguridad/ControlIntentosLogin.cs` | prueba `CON-04` |
| Control de acceso por rol | 14 atributos `[Authorize(Roles = ...)]` | pruebas `PT-03`, `CON-05` |
| Cabeceras de seguridad y `no-store` | `Shared/Seguridad/CabecerasSeguridadMiddleware.cs` | prueba `API-05` |

*Nota.* Las pruebas `PT-*` provienen de la suite de integración original; `API-*` y `CON-*` se agregaron en esta ampliación.

### 2.3 Extensiones válidas no adoptadas

Se evaluaron y quedan fuera de esta entrega, con su justificación:

- **Passkeys / WebAuthn y autenticación sincronizable:** NIST (2025) los reconoce como esquemas aprobados, pero exigen un desafío criptográfico en navegador y registro de credenciales, fuera del alcance de una API de inventario sin cliente de registro de dispositivos.
- **Proveedores federados (Auth0, Firebase Auth, Supabase Auth, Keycloak):** implican dependencia de red externa y configuración de tenant; la línea base exige que la API arranque autónoma con `docker compose up`.
- **mTLS:** requiere infraestructura de certificados entre cliente y servidor; no aplica con un cliente navegador en el despliegue actual.
- **Sesiones con Redis + cookies HTTP-Only:** alternativa válida y más simple de revocar centralmente; se descartó para conservar la estatalidad en la propia API sin añadir un servicio de caché al orquestador. La revocación por `jti` cubre el requisito funcional equivalente (sección 2.2).

---

## 3. Gestión de recursos, memoria y concurrencia

### 3.1 Línea base obligatoria: demostración explícita de manejo seguro de memoria y concurrencia

La demostración se materializa en código y en un endpoint verificable, `POST /api/concurrencia/demo` (rol `Administrador`), que ejecuta dos fases con idéntica carga y compara el resultado: una sin límite de simultaneidad y otra **acotada** con `SemaphoreSlim`. La respuesta declara la estrategia empleada: «Interlocked + Task.WhenAll + SemaphoreSlim; sin lock y sin espera bloqueante».

**Sin condiciones de carrera.** Las cuentas críticas se hacen con operaciones atómicas de `Interlocked` (`Add`, `Increment`, `CompareExchange`) en lugar de incrementos no protegidos sobre variables compartidas (Ben-Ari, 2006). `ContadorConcurrencia.cs` garantiza que cualquier número de tareas simultáneas sume sin pérdida y registra el máximo de concurrencia observado; la fase acotada hace que el valor observado se acerque al tope sin excederlo. La prueba `CON-01` ejecuta la demo con `incrementos = 50`, `tareas = 8` y `limiteConcurrencia = 3` y afirma que ambas fases sumen exactamente 400 incrementos sin pérdidas y que la simultaneidad observada en la fase acotada no supere el tope.

**Sin fugas de memoria.** Dos estructuras en memoria están acotadas por diseño (Jones & Lins, 1996):

1. **Cola de telemetría** (`Shared/Concurrencia/TelemetriaService.cs`): un `Channel` acotado con capacidad 1000 (configurable vía `App:TelemetriaColaCapacidad`), modo `DropWrite`, `SingleReader = true` y **un solo consumidor** (`TelemetriaWorker`, `BackgroundService`). La publicación es `TryWrite` no bloqueante: si la cola está llena, el evento se descarta y se contabiliza (`EventosDescartados`) en lugar de crecer sin límite o de bloquear el hilo de la petición (Microsoft, n.d.-a).
2. **Estado de intentos de login**: `ConcurrentDictionary` acotada a 20 000 entradas con depuración periódica cada 60 segundos (sección 2.2).

Los contenedores de rutas de telemetría (`**/productos/{id}` → `**:id`) están además limitados a 500 claves, de modo que la cardinalidad no puede expandir la memoria sin control.

**Sin bloqueos ni interbloqueos.** No hay `lock` anidados ni esperas sincrónicas sobre recursos compartidos: las operaciones de estado son atómicas y la única exclusión mutua explícita es un `SemaphoreSlim` de una sola cola, sin poseer otros semáforos, por lo que el orden de adquisición no puede generar un ciclo de espera (Ben-Ari, 2006). La demo responde `500 CONCURRENCIA_ROTA` si alguna fase perdiera incrementos, de modo que la invariante es comprobable por cualquier cliente.

### 3.2 Operación asincrónica y workers

El manejo de concurrencia se apoya en la operación asincrónica de .NET (Microsoft, 2023): el middleware `TelemetriaMiddleware.cs` cronometra la petición y publica en la cola sin `await` de entrada/salida, mientras un único worker consumidor procesa eventos en un hilo de segundo plano. Este patrón de cola con trabajador es el mismo que, en sistemas de mayor tráfico, se externaliza a un intermediario como Redis o RabbitMQ (Kleppmann, 2017).

**Tabla 3**

*Evidencias de gestión de memoria y concurrencia*

| Evidencia | Mecanismo | Verificación |
| --- | --- | --- |
| Cola acotada (capacidad 1000, `DropWrite`) | `System.Threading.Channels` + `BackgroundService` | `GET /api/telemetria`, prueba `CON-03` |
| Sumas atómicas sin carrera | `Interlocked` en `ContadorConcurrencia` | prueba `CON-02` |
| Acotamiento de simultaneidad | `SemaphoreSlim` en la fase acotada de la demo | `POST /api/concurrencia/demo` |
| Depuración de estado en memoria | `DepuracionIntentosWorker` (60 s) y tope de 20 000 entradas | prueba `CON-04` |
| Detección de pérdida de incrementos | Respuesta `500 CONCURRENCIA_ROTA` | prueba `CON-01` |

*Nota.* Valores por defecto: `DemoIncrementos = 100`, `DemoTareas = 20`, `DemoConcurrenciaMaxima = 4`.

### 3.3 Extensiones válidas: adoptadas y no adoptadas

- **Adoptada:** operación asincrónica con `async/await` y workers en segundo plano, además de estructuras acotadas para las cuentas compartidas.
- **No adoptadas, con plan de evolución:**
  - *Multithreading con hilos dedicados por petición:* se descartó porque satura el pool de hilos; la demo compara explícitamente la fase sin límite contra la acotada para mostrar por qué el tope es preferible.
  - *Modelo de actores (Akka/Pony) y goroutines/channels (Go):* patrones equivalentes a la cola con consumidor único; su adopción obligaría a un runtime adicional distinto de .NET.
  - *Ownership/borrowing (Rust):* la seguridad en tiempo de compilación de Rust no aplica en un stack C#/TypeScript; la equivalencia operativa se obtiene con inmutabilidad de los DTOs y aislamiento de estado por servicio.
  - *Colas/workers externos (Redis, RabbitMQ, BullMQ):* recomendados cuando varios procesos consuman la telemetría; en el despliegue actual (una instancia de API) la cola en proceso es suficiente y evita un servicio adicional en la orquestación (Kleppmann, 2017).

---

## 4. Verificación

La suite usa xUnit (xUnit, n.d.) y levanta una instancia efímera de SQL Server 2022 con Testcontainers (Testcontainers, n.d.) a través de Docker, Inc. (n.d.):

| Verificación | Resultado | Comando |
| --- | --- | --- |
| Compilación de la solución | Correcta | `cd backend && dotnet build Ingrata.sln` |
| Suite de pruebas de integración (xUnit + Testcontainers con SQL Server 2022) | **39 / 39 en verde** (4 corridas consecutivas) | `cd backend && dotnet test` |
| Contrato de API (`API-01`…`API-05`) | Disponible, `Bearer` documentado, Swagger UI y cabeceras correctos | `dotnet test --filter "FullyQualifiedName~API0"` |
| Concurrencia y seguridad (`CON-01`…`CON-05`) | Sin pérdidas, contador atómico, telemetría, bloqueo `429` y control por rol | `dotnet test --filter "FullyQualifiedName~CON0"` |
| Colección Postman vía Newman | **7 peticiones / 7 aserciones, 0 fallos** | comando de la sección 1.2 |
| Contrato versionado | 24 rutas / 30 operaciones, OpenAPI 3.0.1 | `GET /openapi/v1.json` |

*Nota.* Commits de la ampliación: `67f44d5` (entrega 3: contrato OpenAPI, seguridad y concurrencia) y `ecf610f` (colección de Postman).

---

## Referencias

American Psychological Association. (2020). *Publication manual of the American Psychological Association* (7.ª ed.). https://doi.org/10.1037/0000165-000

Ben-Ari, M. (2006). *Principles of concurrent and distributed programming* (2.ª ed.). Pearson Addison-Wesley.

Docker, Inc. (n.d.). *Docker Compose* [Software]. https://docs.docker.com/compose/

Fielding, R. T. (2000). *Architectural styles and the design of network-based software architectures* [Doctoral dissertation, University of California, Irvine]. https://www.ics.uci.edu/~fielding/pubs/dissertation/top.htm

Google. (2024). *Angular* (Versión 19) [Software]. https://angular.dev/

Jones, M., Bradley, J., & Sakimura, N. (2015a). *RFC 7515: JSON Web Signature (JWS)*. Internet Engineering Task Force. https://doi.org/10.17487/RFC7515

Jones, M., Bradley, J., & Sakimura, N. (2015b). *RFC 7519: JSON Web Token (JWT)*. Internet Engineering Task Force. https://doi.org/10.17487/RFC7519

Jones, R., & Lins, R. (1996). *Garbage collection: Algorithms for automatic dynamic memory management*. John Wiley & Sons.

Kleppmann, M. (2017). *Designing data-intensive applications*. O'Reilly Media.

Microsoft. (2022). *Microsoft SQL Server 2022* [Software]. https://www.microsoft.com/en-us/sql-server

Microsoft. (2023). *.NET 8* [Software]. https://dotnet.microsoft.com/

Microsoft. (n.d.-a). *Channels concept (System.Threading.Channels)*. https://learn.microsoft.com/en-us/dotnet/standard/threading/channels-concept

Microsoft. (n.d.-b). *Configure JWT bearer authentication in ASP.NET Core*. https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication

Microsoft. (n.d.-c). *Overview of ASP.NET Core authentication*. https://learn.microsoft.com/en-us/aspnet/core/security/authentication/

Morris, R. (2024). *Swashbuckle.AspNetCore* (Versión 6.6.2) [Software]. https://github.com/domaindrivendev/Swashbuckle.AspNetCore

National Institute of Standards and Technology. (2010). *Recommendation for password-based key derivation, Part 1: Storage applications* (NIST Special Publication 800-132). U.S. Department of Commerce. https://doi.org/10.6028/NIST.SP.800-132

National Institute of Standards and Technology. (2025). *Digital identity guidelines: Authentication and authenticator management* (NIST Special Publication 800-63B-4). U.S. Department of Commerce. https://doi.org/10.6028/NIST.SP.800-63b-4

OpenAPI Initiative. (n.d.). *OpenAPI specification* (Versión 3.1.0) [Especificación]. https://spec.openapis.org/oas/v3.1.0

OWASP Foundation. (n.d.). *Password storage cheat sheet*. https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html

Postman. (n.d.). *Newman* [Software]. https://github.com/postmanlabs/newman

Redocly. (n.d.). *Redoc* [Software]. https://redocly.com/redoc

SmartBear Software. (n.d.). *Swagger UI* [Software]. https://swagger.io/tools/swagger-ui/

Testcontainers. (n.d.). *Testcontainers for .NET* [Software]. https://dotnet.testcontainers.org/

xUnit. (n.d.). *xUnit.net* [Software]. https://xunit.net/
