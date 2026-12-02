# Steps — Faltantes y Fallas del Proyecto Ingrata

Cada paso es una tarea accionable con prioridad, área, descripción, archivo afectado y criterio de aceptación.

---

## CRÍTICA — Backend

### STEP-001: Existencia leída fuera de transacción en registro de movimiento
**Prioridad:** Crítica  
**Área:** Backend / Movements  
**Archivo:** `backend/src/Ingrata.Api/Modules/Movements/MovimientoService.cs:59-69`  
**Problema:** `RegistrarAsync` lee la existencia DESPUÉS de registrar el movimiento (`_repositorio.ObtenerExistenciaAsync`), pero no hay garantía de que otro movimiento no haya cambiado el saldo entre medio. El valor devuelto puede no reflejar el estado real post-transacción.  
**Acción:** Obtener la existencia resultante dentro de la misma transacción del SP (`sp_RegistrarMovimiento`) o retornar el saldo actualizado desde el procedimiento almacenado.  
**Criterio de aceptación:** El campo `ExistenciaResultante` refleja el saldo real inmediatamente después del registro, sin race condition.

---

### STEP-002: Falta de validación de producto activo antes de registrar movimiento
**Prioridad:** Crítica  
**Área:** Backend / Movements  
**Archivo:** `backend/src/Ingrata.Api/Modules/Movements/MovimientoService.cs:36-72`  
**Problema:** El servicio no valida que el producto esté activo antes de llamar al SP. El SP lo valida (fila 42-48 de `002_procedures.sql`) pero devuelve un error de BD genérico (50004) en lugar de una validación de negocio clara desde C#.  
**Acción:** Agregar validación en `MovimientoService.RegistrarAsync` que verifique `Producto.Activo == true` antes de llamar al repositorio.  
**Criterio de aceptación:** Al registrar un movimiento con producto inactivo, la API responde 400 con mensaje claro desde C#, no error de BD.

---

### STEP-003: Falta de transacción C# para operaciones de movimiento
**Prioridad:** Crítica  
**Área:** Backend / Movements  
**Archivo:** `backend/src/Ingrata.Api/Modules/Movements/MovimientoService.cs`  
**Problema:** Toda la atomicidad del registro de movimiento depende exclusivamente del SP de BD. No hay `TransactionScope` ni `DbContextTransaction` en C# que envuelva la operación.  
**Acción:** Envolver `RegistrarAsync` en un `TransactionScope` o `DbContextTransaction` para garantizar consistencia si el SP falla parcialmente.  
**Criterio de aceptación:** Si el SP falla, no queda estado inconsistente en C#; la excepción se propaga limpiamente.

---

### STEP-004: DashboardService — consulta N+1 para totales de movimientos
**Prioridad:** Crítica  
**Área:** Backend / Dashboard  
**Archivo:** `backend/src/Ingrata.Api/Modules/Dashboard/DashboardService.cs:89-99`  
**Problema:** Se ejecutan 6 consultas separadas (entradas, entregas, mermas × 2 para reversiones) sobre `Movimientos`. En volumes grandes esto genera N+1 y afecta rendimiento.  
**Acción:** Consolidar en una sola consulta con `GROUP BY` y `CASE` para calcular totales de entradas, entregas y mermas netos de reversiones.  
**Criterio de aceptación:** El dashboard ejecuta máximo 2-3 consultas en lugar de 6+ para obtener los totales.

---

### STEP-005: Listado de productos sin paginación
**Prioridad:** Crítica  
**Área:** Backend / Catalog  
**Archivo:** `backend/src/Ingrata.Api/Modules/Catalog/CatalogoRepositorio.cs:116-141`  
**Problema:** `ListarProductosAsync` retorna todos los productos sin paginación ni límite. Con miles de productos esto afecta memoria y red.  
**Acción:** Agregar parámetros `pagina` y `tamano` a `ProductoFiltros` y aplicar `Skip`/`Take` en la consulta EF Core, retornando `RespuestaPaginada<ProductoEntity>`.  
**Criterio de aceptación:** El endpoint `GET /api/productos` soporta paginación y no retorna todos los registros de una vez.

---

### STEP-006: Falta de endpoint para cambiar contraseña propia
**Prioridad:** Crítica  
**Área:** Backend / Auth  
**Archivo:** `backend/src/Ingrata.Api/Modules/Auth/AuthController.cs`  
**Problema:** No existe endpoint `POST /api/auth/cambiar-contrasena` para que un usuario autenticado cambie su propia contraseña. Solo un admin puede cambiarla via `PUT /api/usuarios/{id}`.  
**Acción:** Crear endpoint `POST /api/auth/cambiar-contrasena` que valide contraseña actual y establezca la nueva.  
**Criterio de aceptación:** Usuario autenticado puede cambiar su propia contraseña enviando `contrasenaActual` y `nuevaContrasena`.

---

### STEP-007: Falta de endpoint para revocar todas las sesiones de un usuario
**Prioridad:** Crítica  
**Área:** Backend / Auth  
**Archivo:** `backend/src/Ingrata.Api/Modules/Auth/UsuariosController.cs`  
**Problema:** No hay forma de cerrar todas las sesiones activas de un usuario específico (útil si se sospecha compromiso de cuenta).  
**Acción:** Agregar endpoint `POST /api/usuarios/{id}/revocar-sesiones` (solo Administrador) que elimine todas las entradas de `SesionRevocada` para ese usuario o agregue un marcador de revocación masiva.  
**Criterio de aceptación:** Admin puede revocar todas las sesiones de un usuario desde la API.

---

## CRÍTICA — Frontend

### STEP-008: No hay mecanismo de refresh token
**Prioridad:** Crítica  
**Área:** Frontend / Auth  
**Archivo:** `frontend/src/app/core/auth.service.ts`  
**Problema:** Los JWT expiran en 30 minutos (`JwtOptions.ExpireMinutes = 30`). Cuando expiran, el usuario debe hacer login completo de nuevo. No hay refresh token para renovar silenciosamente.  
**Acción:** Implementar refresh token: el endpoint de login devuelve `accessToken` y `refreshToken`; el interceptor detecta 401 y usa el refresh token para obtener un nuevo access token antes de reintentar la petición original.  
**Criterio de aceptación:** Sesiones de larga duración sin que el usuario tenga que hacer login cada 30 minutos.

---

### STEP-009: No hay verificación proactiva de token expirado
**Prioridad:** Crítica  
**Área:** Frontend / Auth  
**Archivo:** `frontend/src/app/core/auth.interceptor.ts`  
**Problema:** El interceptor solo reacciona a errores 401. No verifica si el token ya expiró antes de enviar la petición, causando fallos innecesarios en la primera petición después de la expiración.  
**Acción:** Agregar lógica para decodificar el JWT (sin validar firma, solo exp) y si `exp` < ahora, intentar refresh o redirigir a login antes de enviar la petición.  
**Criterio de aceptación:** Las peticiones no fallan con 401 solo porque el token expiró; se renueva o se redirige proactivamente.

---

### STEP-010: Validación de saldo insuficiente en frontend puede estar desactualizada
**Prioridad:** Crítica  
**Área:** Frontend / Movements  
**Archivo:** `frontend/src/app/pages/movimiento-nuevo/movimiento-nuevo.component.ts:182-188`  
**Problema:** El componente valida `cantidad > producto.existencia` en el cliente antes de enviar, pero ese saldo puede haber cambiado entre la carga de productos y el clic en "Registrar". El backend ya valida esto en el SP, pero el mensaje del frontend puede no coincidir con el error real.  
**Acción:** Mantener la validación en frontend como UX rápida, pero asegurar que el error del backend (50001/SaldoInsuficiente) se muestre correctamente si ocurre.  
**Criterio de aceptación:** Si el backend rechaza por saldo insuficiente, el frontend muestra el mensaje del backend, no solo el del cliente.

---

### STEP-011: Falta de página de perfil/usuario propio
**Prioridad:** Crítica  
**Área:** Frontend / Usuarios  
**Archivo:** `frontend/src/app/app.routes.ts`  
**Problema:** No hay ruta `/perfil` para que un usuario autenticado vea y edite sus propios datos (nombre, email, contraseña). Solo el admin puede gestionar usuarios via `/usuarios`.  
**Acción:** Crear página `PerfilComponent` con ruta protegida `/perfil` que permita ver datos propios y cambiar contraseña.  
**Criterio de aceptación:** Usuario autenticado puede acceder a `/perfil` y editar su nombre y contraseña.

---

### STEP-012: Falta de confirmación antes de acciones destructivas
**Prioridad:** Alta  
**Área:** Frontend / UX  
**Archivo:** `frontend/src/app/pages/productos/productos.component.ts:338-343`  
**Problema:** Al cambiar estado de producto (activar/desactivar) no hay diálogo de confirmación. Se puede hacer clic accidental.  
**Acción:** Agregar `confirm()` o diálogo modal antes de ejecutar `cambiarEstado`.  
**Criterio de aceptación:** Antes de desactivar/activar un producto se muestra confirmación.

---

### STEP-013: No hay tests unitarios en el frontend
**Prioridad:** Alta  
**Área:** Frontend / Testing  
**Archivo:** `frontend/` (karma/jasmine configurado pero sin tests)  
**Problema:** `package.json` tiene Jasmine/Karma pero no hay archivos `*.spec.ts` escritos.  
**Acción:** Escribir tests unitarios para `AuthService`, `ApiService` y componentes críticos (`LoginComponent`, `MovimientoNuevoComponent`).  
**Criterio de aceptación:** Al menos 10 tests unitarios pasando en `ng test`.

---

## ALTA — Backend

### STEP-014: Falta de rate limiting general en endpoints
**Prioridad:** Alta  
**Área:** Backend / Seguridad  
**Archivo:** `backend/src/Ingrata.Api/Program.cs:188-191`  
**Problema:** Solo existe `ControlIntentosLogin` para el endpoint de login. No hay rate limiting para endpoints de productos, movimientos, usuarios, etc. Un cliente puede hacer miles de peticiones por segundo.  
**Acción:** Agregar middleware de rate limiting (por IP o por usuario autenticado) para todos los endpoints excepto health/swagger.  
**Criterio de aceptación:** Endpoints sensibles tienen límite de peticiones por ventana de tiempo (ej. 100 req/min por IP).

---

### STEP-015: Falta de validación de formato de código de barras
**Prioridad:** Alta  
**Área:** Backend / Catalog  
**Archivo:** `backend/src/Ingrata.Api/Modules/Catalog/Dtos.cs` (ProductoRequest)  
**Problema:** `CodigoBarras` no tiene validación de formato (EAN-13, UPC-A, etc.). Cualquier string se acepta.  
**Acción:** Agregar atributo `[RegularExpression]` o validación personalizada en `ProductoRequest` para verificar formato de código de barras.  
**Criterio de aceptación:** Códigos de barras con formato inválido son rechazados con 400.

---

### STEP-016: Manejador de excepciones no captura SqlException genérica de conexión
**Prioridad:** Alta  
**Área:** Backend / Errores  
**Archivo:** `backend/src/Ingrata.Api/Shared/Errores/ManejadorExcepcionesMiddleware.cs`  
**Problema:** Si SQL Server está caído, `SqlException` con número de error de red no se traduce y devuelve 500 genérico sin mensaje útil.  
**Acción:** Agregar casos en `TraducirNumeroSql` para errores de red/timeout de SQL Server (ej. errores 233, 64, -2).  
**Criterio de aceptación:** Cuando la BD no está disponible, la API responde 503 con mensaje claro, no 500 críptico.

---

### STEP-017: Falta de endpoint de health check configurado
**Prioridad:** Alta  
**Área:** Backend / Infraestructura  
**Archivo:** `backend/src/Ingrata.Api/Program.cs`  
**Problema:** El README menciona `GET /health` pero no se ve configurado en `Program.cs`. Docker Compose usa healthchecks pero el endpoint de la API no está expuesto.  
**Acción:** Agregar `builder.Services.AddHealthChecks()` y `app.MapHealthChecks("/health")` con verificación de conexión a BD.  
**Criterio de aceptación:** `GET /health` responde 200 cuando la API y BD están disponibles.

---

### STEP-018: Falta de configuración de logging estructurado (Serilog/Seq)
**Prioridad:** Media  
**Área:** Backend / Observabilidad  
**Archivo:** `backend/src/Ingrata.Api/Program.cs`  
**Problema:** Se usa `ILogger` básico de .NET sin formato estructurado ni envío a sistema de logs externo.  
**Acción:** Integrar Serilog con sinks para consola y archivo (o Seq/ELK en producción).  
**Criterio de aceptación:** Los logs son JSON estructurado con correlation ID, nivel, y contexto.

---

## MEDIA — Base de Datos

### STEP-019: Columna CodigoBarras agregada con ALTER TABLE (esquema no planificado)
**Prioridad:** Media  
**Área:** Base de Datos  
**Archivo:** `db/001_schema.sql:56-58`  
**Problema:** La columna `CodigoBarras` se agrega con `ALTER TABLE` después del `CREATE TABLE`, indicando que el esquema inicial no la incluyó. Esto es un indicador de diseño incompleto.  
**Acción:** Mover la columna `CodigoBarras` al `CREATE TABLE` de `dbo.Producto` y mantener el ALTER solo para compatibilidad con bases existentes.  
**Criterio de aceptación:** El script `001_schema.sql` crea la tabla Producto con `CodigoBarras` incluido desde el inicio.

---

### STEP-020: Falta de índice compuesto en Usuario para búsquedas frecuentes
**Prioridad:** Media  
**Área:** Base de Datos  
**Archivo:** `db/001_schema.sql:16-26`  
**Problema:** Solo hay índice único en `Identificador`. No hay índice compuesto para búsquedas por `RolId + Activo` (usado en `ContarAdministradoresActivosAsync`).  
**Acción:** Agregar índice `IX_Usuario_Rol_Activo` en `dbo.Usuario(RolId, Activo)`.  
**Criterio de aceptación:** Consultas de conteo de administradores activos usan índice y no escanean tabla completa.

---

## MEDIA — Frontend

### STEP-021: Falta de manejo consistente de estados de carga
**Prioridad:** Media  
**Área:** Frontend / UX  
**Archivo:** Varios componentes en `frontend/src/app/pages/`  
**Problema:** Algunos componentes muestran skeletons al cargar (`productos.component.ts`), otros no (`movimiento-nuevo.component.ts`). Experiencia inconsistente.  
**Acción:** Estandarizar indicadores de carga (spinner/skeleton) en todos los componentes que hacen peticiones HTTP.  
**Criterio de aceptación:** Todos los componentes muestran estado de carga mientras esperan respuesta de la API.

---

### STEP-022: No hay validación de formato de código de barras en el frontend
**Prioridad:** Media  
**Área:** Frontend / Validación  
**Archivo:** `frontend/src/app/pages/productos/productos.component.ts:132`  
**Problema:** El campo de código de barras en el formulario de producto no valida formato (EAN-13, UPC).  
**Acción:** Agregar `Validators.pattern` para código de barras en el form reactivo.  
**Criterio de aceptación:** Códigos de barras con formato inválido muestran error de validación en el formulario.

---

### STEP-023: Falta de paginación en el frontend para listado de productos
**Prioridad:** Media  
**Área:** Frontend / Catálogo  
**Archivo:** `frontend/src/app/core/api.service.ts:63-78`  
**Problema:** `getProductos` no envía parámetros de paginación (`pagina`, `tamano`). Si el backend agrega paginación (STEP-005), el frontend no la usará.  
**Acción:** Agregar parámetros `pagina` y `tamano` a `getProductos` y actualizar `Producto` listado para mostrar paginación.  
**Criterio de aceptación:** El frontend solicita y muestra productos paginados.

---

## BAJA — DevOps / Infraestructura

### STEP-024: Falta de archivo .dockerignore
**Prioridad:** Baja  
**Área:** DevOps  
**Archivo:** `.dockerignore` (no existe)  
**Problema:** No hay `.dockerignore`, por lo que `node_modules`, `bin`, `obj` pueden incluirse en las imágenes Docker, aumentando tamaño y riesgo de seguridad.  
**Acción:** Crear `.dockerignore` excluyendo `node_modules/`, `bin/`, `obj/`, `.env`, `.git/`.  
**Criterio de aceptación:** Imágenes Docker más pequeñas y sin archivos sensibles.

---

### STEP-025: Falta de CI/CD pipeline (GitHub Actions)
**Prioridad:** Baja  
**Área:** DevOps  
**Archivo:** `.github/workflows/` (no existe)  
**Problema:** No hay pipeline automatizado para build, test y deploy.  
**Acción:** Crear workflow de GitHub Actions que: build de .NET, ejecute `dotnet test`, build de Angular, ejecute `ng test`, y haga Docker build.  
**Criterio de aceptación:** Push a `main` ejecuta pruebas automáticas.

---

### STEP-026: Falta de Postman/Newman tests automatizados
**Prioridad:** Baja  
**Área:** Testing / API  
**Archivo:** `docs/postman/InventarioIngrata.postman_collection.json`  
**Problema:** La colección Postman tiene 30 peticiones pero no hay tests escritos en los requests (scripts de prueba).  
**Acción:** Agregar tests de estado (200, 401, 403, 409) en los requests críticos de la colección Postman.  
**Criterio de aceptación:** `newman run` valida que los endpoints críticos respondan correctamente.

---

## BAJA — Documentación

### STEP-027: Documentación de errores de API incompleta
**Prioridad:** Baja  
**Área:** Documentación  
**Archivo:** `README.md`  
**Problema:** El README lista algunos códigos de error pero no todos (no documenta 50001-50010 de los SP de BD).  
**Acción:** Agregar tabla completa de códigos de error de la API y de los procedimientos almacenados.  
**Criterio de aceptación:** README documenta todos los códigos de error posibles con su significado y HTTP status.

---

## Resumen por prioridad

| Prioridad | Cantidad | Steps |
|-----------|----------|-------|
| Crítica | 11 | STEP-001 a STEP-011 |
| Alta | 5 | STEP-012 a STEP-016 |
| Media | 6 | STEP-017 a STEP-022 |
| Baja | 5 | STEP-023 a STEP-027 |

**Total:** 27 steps

---

## Cómo usar este documento

1. Cada step es una tarea independiente que puede asignarse a un desarrollador.
2. Los steps Críticos (STEP-001 a STEP-011) deben resolverse antes de considerar el listo para producción.
3. Al completar un step, marcarlo como `[x]` y hacer commit con referencia al step (ej. `git commit -m "fix: STEP-005 ..."`).
4. Revisar tests después de cada cambio: `dotnet test` en backend y `ng test` en frontend.
