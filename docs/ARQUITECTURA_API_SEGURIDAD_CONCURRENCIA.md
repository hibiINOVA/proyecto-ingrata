# Arquitectura de API, seguridad y concurrencia

Documentación técnica de los tres ejes evaluados: **contrato de API (OpenAPI/Swagger)**,
**autenticación/autorización/seguridad de datos** y **manejo de memoria y concurrencia**.

| Eje | Implementación | Evidencia verificable |
| --- | --- | --- |
| Contrato de API | Swashbuckle/OpenAPI 3.0 + Swagger UI + colección Postman | `/docs`, `/openapi/v1.json`, `docs/openapi.json`, `docs/postman/` (30 peticiones, Newman 7/7), pruebas `API-01…API-05` |
| Auth / seguridad | JWT (HMAC-SHA256) + PBKDF2-SHA256 + RBAC + bloqueo 429 | pruebas `PT-01…PT-03`, `CON-04`, `CON-05` |
| Memoria / concurrencia | Canal acotado + consumidor único, `Interlocked`, `SemaphoreSlim`, limpieza de estado | pruebas `CON-01…CON-03` y endpoint `/api/concurrencia/demo` |

---

## 1. Arquitectura de API y documentación

### 1.1 Especificación OpenAPI (línea base)

- **Swagger UI:** `http://localhost:8090/docs` (interactivo, con autorización persistente).
- **Contrato machine-readable:** `http://localhost:8090/openapi/v1.json` (OpenAPI 3.0.1).
- **Contrato versionado en el repositorio:** [`docs/openapi.json`](openapi.json).

El contrato se genera **desde el código** (anotaciones XML + atributos), por lo que nunca se
desincroniza de la implementación:

- `builder.Services.AddSwaggerGen(...)` en `backend/src/Ingrata.Api/Program.cs` (info, esquema
  `Bearer`, inclusiones del XML y filtros).
- Comentarios XML en controladores/acciones (`<summary>`, `<param>`, `<response>`), habilitados
  con `GenerateDocumentationFile` en `Ingrata.Api.csproj`.
- `FiltroRespuestasError` (`Shared/OpenApi/FiltroRespuestasError.cs`) agrega a cada operación:
  agrupación por recurso (`tags`), requisito de seguridad `Bearer` (excepto operaciones anónimas)
  y las respuestas de error `400 / 401 / 403 / 404 / 409 / 429` con su cuerpo
  `{ codigo, mensaje }`.

### 1.2 Cómo regenerar el contrato versionado

```bash
cd backend
dotnet run --project src/Ingrata.Api -- --dump-openapi ../../docs/openapi.json
```

El modo `--dump-openapi` construye la aplicación, serializa el documento y sale **sin tocar la
base de datos** (usa valores de conexión ficticios si faltan variables de entorno).

### 1.3 Superficie documentada (24 rutas / 30 operaciones)

| Grupo | Rutas |
| --- | --- |
| Autenticación | `POST /api/auth/login` (anónimo), `POST /api/auth/logout` |
| Usuarios (admin) | `GET/POST /api/usuarios`, `GET/PUT /api/usuarios/{id}`, `PATCH /api/usuarios/{id}/estado` |
| Catálogo | `GET/POST /api/productos`, `GET/PUT /api/productos/{id}`, `PATCH …/estado`; ídem `/api/marcas`, `/api/categorias` |
| Movimientos | `POST /api/movimientos/{entradas|entregas|mermas}`, `POST /api/movimientos/{id}/anulacion` (admin), `GET /api/movimientos` |
| Consultas | `GET /api/dashboard`, `GET /api/bitacora` (admin) |
| Concurrencia | `GET /api/telemetria` (admin), `POST /api/concurrencia/demo` (admin) |
| Salud | `GET /health` |

### 1.4 Colección Postman (extensión)

Generada desde el propio contrato (`docs/openapi.json`) y versionada en el repositorio:

| Archivo | Contenido |
| --- | --- |
| [`docs/postman/InventarioIngrata.postman_collection.json`](postman/InventarioIngrata.postman_collection.json) | 30 peticiones en 8 carpetas numeradas (`01 Autenticacion` … `99 Cierre de sesion`), una por operación del contrato |
| [`docs/postman/InventarioIngrata.postman_environment.json`](postman/InventarioIngrata.postman_environment.json) | `base_url`, `admin_identificador` y `admin_password` (secreto, vacío por defecto) |

Detalle de la colección:

- **Variables de colección:** `base_url`, `jwt_token` y los identificadores de ruta
  (`producto_id`, `categoria_id`, `marca_id`, `usuario_id`, `movimiento_id`).
- **Sesión:** la prueba de `POST /api/auth/login` guarda el JWT en `{{jwt_token}}`; el resto de
  las peticiones protegidas envían `Authorization: Bearer {{jwt_token}}`. `logout` revoca el
  token, por eso vive en la carpeta `99 Cierre de sesion` (siempre al final).
- **Pruebas:** cada petición tiene un `pm.test` con el código 2xx documentado en el contrato.
- **Cuerpos:** los obligatorios traen `""` como marcador (se completan antes de enviar) y los
  opcionales `null`, de modo que ningún ejemplo rompe el enlace de tipos (`Guid?`, `DateTime?`).
- **Orden de carpetas:** `01 Autenticacion → 02 Usuarios → 03 Catalogo → 04 Movimientos →
  05 Consultas → 06 Salud → 07 Concurrencia → 99 Cierre de sesion`.

Regeneración determinista desde el contrato (`python3 docs/postman/generar_coleccion.py`,
mismo `openapi.json` → misma colección, sin dependencias más allá de la biblioteca estándar).

Verificación automatizada (Newman, 7 peticiones / 7 aserciones en verde contra el stack local):

```bash
npx newman run docs/postman/InventarioIngrata.postman_collection.json \
  --environment docs/postman/InventarioIngrata.postman_environment.json \
  --env-var admin_password="$BOOTSTRAP_ADMIN_PASSWORD" \
  --folder "01 Autenticacion" --folder "05 Consultas" --folder "06 Salud" \
  --folder "07 Concurrencia" --folder "99 Cierre de sesion (revoca el token)"
```

También puede importarse el contrato OpenAPI tal cual (*Import → File → `docs/openapi.json`*)
o servirse con Redoc / Prism para documentación de solo lectura.

- Códigos de error documentados en `README.md` y en la descripción del contrato.

---

## 2. Autenticación, autorización y seguridad de datos

### 2.1 Autenticación con JWT

- `POST /api/auth/login` valida credenciales y firma un **JWT HMAC-SHA256**
  (`Modules/Auth/JwtTokenService.cs`) con `jti`, `usuario_id` e `rol`, vigencia
  `Jwt:ExpireMinutes` (30 min por defecto) y `ClockSkew` de 1 minuto.
- Middleware `JwtBearer` (`Program.cs`) valida issuer, audience, llave, vida útil y, en
  `OnTokenValidated`, dos condiciones adicionales:
  1. el `jti` **no** está en `SesionesRevocadas` (logout → revocación inmediata);
  2. la cuenta sigue **activa** (baja lógica corta el acceso al instante).
- `POST /api/auth/logout` revoca el `jti` (HU-02).

### 2.2 Hashing de contraseñas (algoritmo seguro)

`Shared/Validacion/PasswordHasher.cs` — **PBKDF2-SHA256**:

- 100.000 iteraciones, sal aleatoria de 16 bytes **por usuario**, clave derivada de 32 bytes.
- Formato almacenado: `PBKDF2|100000|<sal>|<clave>` (nunca se guarda el secreto en claro).
- Comparación con `CryptographicOperations.FixedTimeEquals` (sin fugas por tiempo de comparación).

### 2.3 Autorización (RBAC)

- `[Authorize]` a nivel de controlador/acción y `[Authorize(Roles = "Administrador")]` para
  catálogo en escritura, usuarios, bitácora, anulaciones, telemetría y demo de concurrencia.
- Respuestas `401`/`403` personalizadas + evento de bitácora `acceso_rechazado` (`Program.cs`).

### 2.4 Protección de datos y del servicio

| Control | Implementación |
| --- | --- |
| Bloqueo por fuerza bruta | `Shared/Seguridad/ControlIntentosLogin.cs`: máx. `App:LoginMaxIntentos` (5) fallos por `identificador|ip` en ventana de `App:LoginVentanaMinutos` (5 min) → **429 `LIMITE_ALCANZADO`**. Se verifica **antes** de consultar la base. |
| Respuesta uniforme | Login inválido y bloqueado no revelan si la cuenta existe; mensaje genérico. |
| Cabeceras HTTP | `CabecerasSeguridadMiddleware`: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Permissions-Policy`, `Cross-Origin-*`; `Cache-Control: no-store` en `/api/auth/*` y `/api/usuarios/*`. |
| CORS | Origen único configurable (`Cors:AllowedOrigin`), sin `AllowAnyOrigin`. |
| Secretos | `.env` fuera del repositorio; `.env.example` sin valores reales; validación de `Jwt:Key ≥ 32` caracteres al arrancar. |
| Auditoría | Bitácora inmutable (triggers `INSTEAD OF UPDATE/DELETE`) de logins, rechazos y cambios. |

---

## 3. Gestión de memoria, recursos y concurrencia

Los tres mecanismos siguientes conviven en la misma API y son observables desde fuera.

### 3.1 Cola acotada de telemetria (canal + consumidor único)

`Shared/Concurrencia/TelemetriaService.cs` y `TelemetriaMiddleware.cs`:

- Cada petición publica `método + ruta + estado + duración` con `TryWrite` (**nunca bloquea** ni
  espera I/O) en un `Channel` **acotado** (`App:TelemetriaColaCapacidad`, 1000 por defecto,
  `BoundedChannelFullMode.DropWrite`): la memoria tiene **tope duro**; si está lleno, el evento se
  descarta y se contabiliza en `eventosDescartados`.
- Un único `BackgroundService` (`TelemetriaWorker`) lee la cola y agrega en un
  `ConcurrentDictionary` con `Interlocked` → **sin race conditions** (un solo consumidor) y sin
  hilos bloqueados (TODO el camino es `async/await`, sin `.Result`/`.Wait()`).
- Las rutas se normalizan (`/api/productos/123` → `/api/productos/:id`) y el mapa está limitado a
  500 claves: el catálogo de claves tampoco crece sin límite.
- **Verificación:** `GET /api/telemetria` (admin) devuelve `colaCapacidad`,
  `eventosProcesados`, `eventosDescartados` y las rutas más consultadas → prueba `CON-03`.

### 3.2 Estado compartido con operaciones atómicas (sin `lock`)

- `ContadorConcurrencia` (`Shared/Concurrencia/ContadorConcurrencia.cs`): suma con
  `Interlocked.Add` y máximo con `CompareExchange`; sin bloqueos y sin pérdidas de incrementos.
- `ControlIntentosLogin`: `ConcurrentDictionary` + `Interlocked.Increment`; cada entrada lleva su
  propia fecha de vencimiento y **solo se elimina cuando esa ventana terminó**
  (`DepuracionIntentosWorker` barre cada minuto) → el estado en memoria es acotado (**sin fugas**)
  y jamás se borra una ventana activa. Capacidad máxima de 20 000 entradas por si hubiera presión.

### 3.3 Demostración explícita: `POST /api/concurrencia/demo` (admin)

Ejecuta dos fases sobre contadores locales y sobre el contador global compartido:

1. **Sin límite:** `tareas` trabajos simultáneos con `Task.WhenAll` e `Interlocked.Increment`.
2. **Acotada:** los mismos trabajos tras `SemaphoreSlim(limite)`, demostrando que la simultaneidad
   observada **nunca supera** el límite declarado.

Respuesta (resumida): `esperado`, `obtenido`, `sinPerdidas`, `concurrenciaMaximaObservada`,
`limiteConcurrencia`, `contadorCompartidoGlobal` y `estrategia`. Si algún incremento se perdiera,
el endpoint responde **500 `CONCURRENCIA_ROTA`**: la invariante queda autoverificada.

```bash
TOKEN=$(curl -s -X POST http://localhost:8090/api/auth/login -H 'Content-Type: application/json' \
  -d '{"identificador":"admin","password":"<BOOTSTRAP_ADMIN_PASSWORD>"}' | python3 -c 'import sys,json;print(json.load(sys.stdin)["token"])')

curl -s -X POST http://localhost:8090/api/concurrencia/demo \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"incrementos":100,"tareas":20,"limiteConcurrencia":4}'
```

### 3.4 Verificación automatizada

```bash
cd backend && dotnet test
```

| Prueba | Qué demuestra |
| --- | --- |
| `CON-01` | Sin pérdidas de incrementos y `concurrenciaMaximaObservada ≤ límite`. |
| `CON-02` | 5 peticiones HTTP concurrentes: el contador global exacto (`base + 1000 + 2`). |
| `CON-03` | La cola acotada procesa los eventos de 12 peticiones concurrentes y expone su estado. |
| `CON-04` | Bloqueo de fuerza bruta: 4×401 y luego 429 `LIMITE_ALCANZADO`. |
| `CON-05` | Telemetría/demo exigen rol Administrador (403) o token (401). |
| `API-01…05` | Contrato OpenAPI, esquema Bearer, respuestas de error, Swagger UI y cabeceras. |

Suite completa: **39/39 pruebas en verde** (3 corridas consecutivas verificadas).

---

## 4. Notas de operación

- **Orden de middleware** (`Program.cs`): excepciones → telemetría → cabeceras de seguridad →
  CORS → autenticación → autorización → endpoints. La telemetría observa el código de estado final
  incluso cuando el manejador de excepciones responde.
- **Variables nuevas** (opcionales, con valores por defecto en `appsettings.json`):
  `App__LoginMaxIntentos`, `App__LoginVentanaMinutos`, `App__TelemetriaColaCapacidad`,
  `App__DemoIncrementos`, `App__DemoTareas`, `App__DemoConcurrenciaMaxima`.
- **Swagger UI se publica también en producción** en este proyecto académico; para ocultarlo,
  condicione `app.UseSwagger()/UseSwaggerUI()` a `builder.Environment.IsDevelopment()`.
