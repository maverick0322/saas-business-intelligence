# AGENTS.md — saas-business-intelligence

## 1. Propósito, autoridad y estado de diseño

Servicio Business Intelligence (BI) de **SaaS Vital**, proyecto académico multitenant de clínicas para dos desarrolladores y plazo acotado, exclusivamente con datos sintéticos. No es una plataforma hospitalaria integral ni un producto certificado para datos reales.

Repositorio: `maverick0322/saas-business-intelligence`.

**Decisiones ratificadas (BI-00, dictamen `BI00_DESIGN_APPROVED_WITH_CONDITIONS`):**
- Backend **.NET 10 / ASP.NET Core**.
- **Vertical Slice Architecture ligera**, servicio **stateless**, sin persistencia propia.
- **API Composition REST** sobre agregados autorizados de los servicios propietarios, sin lectura directa de sus bases.
- Separación entre contratos externos de proveedores, transformación/cálculo y modelos de respuesta de BI.
- Clientes HTTP tipados (`IHttpClientFactory`) para integraciones cuando se autoricen.
- Autenticación JWT **RS256** emitida exclusivamente por Identity (`IDENTITY-SEC-01`) y propagación controlada del JWT original hacia proveedores autorizados.
- Consultas concurrentes acotadas y tolerancia a fallos parciales.
- Dos endpoints funcionales de dashboard previstos para incrementos posteriores:
  - `GET /v1/bi/platform/dashboard`
  - `GET /v1/bi/clinic/dashboard`

Este documento contiene reglas permanentes y el alcance acordado; **no es un encargo ejecutable ni autoriza cambios por sí mismo**. El responsable del proyecto aprueba alcance, contratos, operaciones Git y despliegues. Antes de editar, leer README, ADR, política Git/CI/CD, contratos reales de proveedores, documentación del incremento y cualquier instrucción aplicable, si existen. Distinguir confirmado, propuesta, inferencia, pendiente y evidencia verificada. No convertir contratos candidatos, muestras, respuestas simuladas ni métricas de laboratorio en contratos acreditados o reglas permanentes. Ante contradicción material, informar y detener únicamente la parte dependiente.

## 2. Alcance funcional: CU-16, ocho KPI

Exactamente ocho KPI administrativos de CU-16; no ampliar su número ni introducir otros módulos sin decisión explícita.

| Actor / Panel | Indicador | Fuente propietaria |
|---|---|---|
| SuperAdmin (`SUPER_ADMIN`) | Clínicas por estado operativo | Platform |
| SuperAdmin (`SUPER_ADMIN`) | Ocupación de planes | Platform + Identity |
| SuperAdmin (`SUPER_ADMIN`) | Actividad de citas | Agenda |
| SuperAdmin (`SUPER_ADMIN`) | Consumo documental | Documents |
| AdminClinica (`ADMIN_CLINICA`) | Actividad de agenda | Agenda |
| AdminClinica (`ADMIN_CLINICA`) | Consultas realizadas | Clinical |
| AdminClinica (`ADMIN_CLINICA`) | Cobros registrados | Billing |
| AdminClinica (`ADMIN_CLINICA`) | Estado de cortes | Billing |

- BI consulta agregados autorizados, combina, valida, normaliza y transforma resultados; no accede a bases ajenas, tablas, SQL, `DbContext`, entidades compartidas ni archivos clínicos. No recibe credenciales de PostgreSQL, claves de cifrado de tenants ni participa en aprovisionamiento.
- Platform posee estados operativos, planes, vigencias y cuotas efectivas. Identity posee cuentas, sesiones y roles. Agenda posee citas; Clinical posee atenciones y expediente; Documents posee archivos y metadatos; Billing posee cobros y cortes. BI no modifica estos recursos ni reconstruye sus reglas propietarias a partir de datos individuales.
- SuperAdmin recibe únicamente agregados administrativos globales autorizados; AdminClinica se limita al tenant autenticado. No exponer pacientes, expedientes, notas, diagnósticos, adjuntos, documentos individuales, directorios de cuentas ni credenciales.
- Fuera del alcance: EF Core, Npgsql, PostgreSQL propio, Redis, RabbitMQ, MediatR, ETL, Data Warehouse, Medallion, OLAP, CQRS distribuido, persistencia preventiva, proyecciones asíncronas, exportaciones, BI predictivo, reportes programados y funcionalidades de frontend.

## 3. Reglas semánticas y contratos de composición

- **Clínicas por estado:** contar estado operativo actual (`PENDIENTE_ADMIN`, `ACTIVA`, `SUSPENDIDA`). Conservar la distinción entre estado operativo, vigencia comercial y acceso efectivo (`mayAuthenticate` / `may_authenticate`). Una clínica `ACTIVA` con vigencia comercial vencida sigue `ACTIVA`.
- **Ocupación de planes:** combinar por identificador de tenant cuentas habilitadas de Identity (no sesiones conectadas ni cuentas globales) y cuotas efectivas de Platform de universos compatibles de tenants; nunca usar la capacidad máxima general del plan como sustituto. `totalEffectiveMaxActiveAccounts` de Platform incluye cuotas positivas de todos los tenants; `byPlan` incluye solo tenants con plan asignado. No inferir vigencia de una cuota sin plan ni suponer cero ante un tenant omitido por Identity. Porcentaje agrupado: `100 * suma(cuentas habilitadas) / suma(cuotas efectivas)` del mismo universo, sin mezclar denominadores ni promediar ratios sin justificar.
- **Actividad de citas / agenda:** conteos por clínica, periodo y estado según Agenda; una cita completada no acredita atención finalizada.
- **Consumo documental:** cantidad y volumen por clínica con unidad explícita y semántica acordada; no descargar archivos ni interpretar volumen registrado como espacio físico sin evidencia.
- **Consultas realizadas:** corresponden exclusivamente a **atenciones finalizadas** según Clinical, por especialista y periodo; no citas atendidas ni notas cerradas.
- **Cobros registrados:** importes en MXN usando `decimal`, agrupados por especialista, método y periodo; no sumar monedas distintas ni confundir cobros con ingresos netos, facturación SaaS o fondos bancarios.
- **Estado de cortes:** conteo y monto por estado (`PREPARADO`, `OBSERVADO`, `CONFIRMADO`) según Billing; Billing `NOT_APPLICABLE` únicamente cuando la fuente autorizada lo acredita.
- **Tiempo:** calendario **GMT-6 fijo** (`-06:00`), fechas `YYYY-MM-DD`, inicio inclusivo y fin exclusivo internamente para días completos. Usar `TimeProvider` explícito para tiempo controlable; no depender de la zona horaria del host ni presentar estados/cuotas actuales como reconstrucciones históricas.

Contratos de Platform ya verificados en su revisión correspondiente (a confirmar antes de consumir):
- `GET /v1/bi/aggregates/tenants-by-state` (`kpiKey=platform.tenants_by_operational_state`).
- `GET /v1/bi/aggregates/contracted-capacity` (`kpiKey=platform.contracted_capacity`).

Sobre uniforme de cada KPI:
- `kpiKey`
- `status`: `AVAILABLE`, `UNAVAILABLE` o `NOT_APPLICABLE`
- `data` (`null` cuando `status != AVAILABLE`, salvo cambio expresamente aprobado)
- `evaluatedAt` en GMT-6 fijo (ISO 8601 con offset `-06:00`)

Reglas de composición y fallo:
- `AVAILABLE`: dato válido y cobertura acreditada; cero es legítimo únicamente cuando la fuente acredita ausencia real de registros.
- `UNAVAILABLE`: fallo de fuente, timeout, transporte, autorización interservicio, contrato incompatible o cobertura insuficiente. Un fallo de origen o HTTP 503 nunca debe producir artificialmente una métrica con valor cero ni reutilizar valores anteriores.
- `NOT_APPLICABLE`: condición de negocio acreditada por la fuente; nunca inferirlo de un error o lista vacía.
- Un fallo de datos de un KPI no impide entregar los demás KPI independientes cuando la solicitud sigue autorizada. Un fallo de autorización rechaza la solicitud completa (fallo cerrado), nunca se disfraza como KPI no disponible.
- No presentar contratos candidatos o dependencias pendientes como integraciones acreditadas.

## 4. Seguridad multitenant e interservicio

- Identity es autoridad de cuentas, sesiones y roles (`IDENTITY-SEC-01`); Platform de estado operativo, vigencia y acceso efectivo; cada propietario de fuente autoriza sus propios recursos. Gateway no sustituye la autorización de BI ni de los proveedores.
- JWT Bearer emitido exclusivamente por Identity: **RS256**, clave pública RSA >= 2048 bits, `iss=saas-identity`, `aud=vital-saas`, `ClockSkew=30s`, `MapInboundClaims=false`, claim `role`, `sub` UUID válido no vacío. Rechazar `HS256`, `none`, claves privadas y fallbacks inseguros.
- Roles cerrados: `SUPER_ADMIN` sin `tenant_id` (panel global); `ADMIN_CLINICA` con UUID de tenant válido no vacío (panel propio). `ESPECIALISTA` y `AUXILIAR` no autorizados para CU-16. Rechazar discrepancias de ámbito antes de consultar fuentes; nunca confiar en `tenant_id`, rol o usuario suministrados como header/parámetro sin autorización.
- Propagación controlada del JWT original únicamente hacia proveedores internos autorizados para esa operación. Desactivar redirecciones o impedir reenvío de credenciales a destinos no autorizados. No emitir tokens, adquirir refresh tokens, compartir claves privadas ni usar credenciales de SuperAdmin para eludir permisos de AdminClinica.
- Verificar vigencia efectiva de actor/rol/tenant antes de entregar paneles; fallo cerrado ante dependencia de autorización indisponible.
- Transporte TLS con validación de cadena/CA/hostname en canales acordados, sin callbacks permisivos. Principio de mínimo privilegio y seguridad por defecto; no introducir mTLS, PKI dinámica o gestión de secretos avanzada sin autorización.
- No registrar ni exponer secretos, JWT, headers de autenticación, credenciales, DSN, metadata completa, payloads clínicos ni información sensible en repositorio, imágenes, logs, pruebas o respuestas. Usar datos sintéticos.

## 5. Principios de ingeniería obligatorios y proporcionalidad

- **SOLID:** aplicar individualmente SRP, OCP, LSP, ISP y DIP cuando corresponda, sin abstracciones rituales, jerarquías especulativas ni una interfaz automática por cada clase.
- **KISS:** preferir soluciones sencillas que satisfagan completamente los requisitos, incluidos escenarios negativos.
- **YAGNI:** no implementar componentes, capas, patrones, paquetes ni funcionalidades especulativas o de incrementos no autorizados.
- **DRY:** evitar duplicación de conocimiento e invariantes sin abstracciones prematuras ni utilidades globales heterogéneas.
- **Clean Code:** nombres expresivos, métodos cohesionados, responsabilidades claras, guard clauses, anidamiento superficial, nulabilidad explícita, legibilidad y consistencia; sin código muerto ni TODOs huérfanos. Preferir capacidades nativas de ASP.NET Core / .NET 10 y justificar cada dependencia externa.
- **Alta cohesión y bajo acoplamiento:** no replicar automáticamente la Clean Architecture de Clinical ni la arquitectura hexagonal de Identity.
- **Complejidad ciclomática:** objetivo orientativo menor o igual a 10 por método. Justificar excepciones y evitar fragmentación artificial.
- **Manejo correcto de excepciones:** ordenar bloques `catch` desde la excepción más específica hasta la más general. No silenciar errores, capturar `Exception` indiscriminadamente ni utilizar excepciones como flujo ordinario. Propagar `OperationCanceledException` ante cancelación del solicitante y diferenciarla de timeouts propios de integración. Conservar stack trace con `throw;`.
- **Logging estructurado:** mediante `ILogger<T>`, con niveles apropiados (`Information`, `Warning`, `Error`, `Critical` según gravedad real), placeholders estructurados, correlación y latencia; sin volcar payloads ni secretos. No usar `Console.WriteLine` como sustituto en producción.
- **Asincronía y recursos:** propagación de `CancellationToken` en toda E/S, asincronía real (sin `.Result`, `.Wait()`, `async void` ni fire-and-forget), liberación correcta con `using`/`await using` y timeouts acotados cuando exista E/S remota.
- **Seguridad por defecto, mínimo privilegio y fallo cerrado en autorización.**
- **Pruebas significativas de comportamiento:** no pruebas artificiales ni asserts triviales para incrementar cobertura.

### Proporcionalidad de las implementaciones

La simplicidad no implica insuficiencia técnica. Las soluciones deben ser completas, robustas, mantenibles y proporcionadas a la problemática que resuelven.

- No utilizar KISS o YAGNI para justificar la omisión de validaciones, controles de seguridad, manejo de errores, integridad de contratos, pruebas o responsabilidades necesarias.
- Tampoco utilizar SOLID, patrones de diseño, extensibilidad futura o arquitecturas complejas para justificar capas, interfaces, dependencias y componentes innecesarios.
- Evitar tanto la sobreingeniería como la subingeniería. Toda decisión técnica debe contribuir efectivamente al alcance y a la calidad del software.

## 6. Estructura técnica, pruebas y Docker

- Estructura objetivo según avance de incrementos: `src/Saas.Bi.Api/` (`Features/`, `Integrations/`, `Security/`, `Composition/` únicamente cuando tengan responsabilidad real) y `tests/Saas.Bi.IntegrationTests/` (y `tests/Saas.Bi.UnitTests/` cuando exista lógica pura de negocio). No crear carpetas vacías ni clases/interfaces artificiales.
- Target framework `net10.0`, `Nullable` habilitado, `ImplicitUsings` habilitado, `global.json` compatible con SDK 10, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.gitattributes`, `.gitignore`, `.dockerignore`.
- Health probes `/health/live` y `/health/ready`: documentar su alcance real (`process-only` en BI-01; no afirmar conectividad de los seis proveedores desde una sonda de proceso).
- Pruebas con xUnit compatible con .NET 10 y `WebApplicationFactory` sobre el host real; sin EF InMemory, PostgreSQL ni Testcontainers en BI. Dobles HTTP y JWT sintéticos solo para pruebas controladas, nunca presentados como integración viva.
- Dockerfile multietapa con imágenes oficiales .NET 10 (SDK separado de runtime ASP.NET Core), compilación/publicación `Release`, puerto interno `8080`, usuario no root (`$APP_UID`), metadatos OCI y sin SDK ni archivos innecesarios en la imagen final.
- Validar localmente con recursos temporales propios e identificables; no detener, eliminar ni modificar contenedores ajenos ni ejecutar `docker system prune`.

## 7. Git, CI/CD, roadmap y protocolo

Flujo del proyecto:

`feature/*` desde `develop` → PR a `develop` → CI → PR a `main` → publicación GHCR → PR en `saas-infra` actualizando digest → Argo CD / K3s.

Tras promoción por merge commit, sincronizar `main` → `develop` mediante **merge commit** (no `squash`). Commits convencionales (`feat:`, `fix:`, `docs:`, `test:`, `ci:`, `chore:`, `refactor:`).

Workflow `.github/workflows/ci.yml`:
- Disparadores: `pull_request` y `push` hacia `develop` y `main`.
- Checks obligatorios: `Build and test (.NET 10)`, `Docker build verification`, `Publish image to GHCR` (solo en `push` a `main` y dependiente de ambos jobs anteriores, publicando la misma imagen validada sin reconstrucción).
- Imagen `ghcr.io/maverick0322/saas-business-intelligence:<SHA>`, sin etiqueta `latest`, registrando digest inmutable y SHA en `GITHUB_STEP_SUMMARY`.
- Acciones oficiales fijadas por SHA completo verificable, `persist-credentials: false`, `contents: read` en validación, `packages: write` únicamente en publicación, `GITHUB_TOKEN` (no PAT), sin `pull_request_target` ni secretos de despliegue.

Roadmap aprobado:
- **BI-00:** diseño y conciliación, cerrado (`BI00_DESIGN_APPROVED_WITH_CONDITIONS`).
- **BI-01:** base técnica, Docker, health checks, CI/CD, documentación inicial y pruebas técnicas, cerrado (`BI01_COMPLETE_PASS`).
- **BI-02:** seguridad JWT RS256, verificación efectiva vía `/v1/auth/me`, infraestructura HTTP, sobre uniforme, periodos GMT-6 y coordinador de composición (`docs/architecture/BI-02-SECURITY-COMPOSITION.md`).
- **BI-03:** dashboard SuperAdmin.
- **BI-04:** dashboard AdminClinica.
- **BI-05:** integración real, auditoría, promoción/publicación cuando se autorice y handoff a infraestructura.

Prohibiciones permanentes:
- No realizar `git add`, `commit`, `push`, PR, merge, force push, borrado de ramas, promoción, publicación GHCR, despliegue ni cambios en rulesets sin autorización expresa del encargo.
- No modificar `saas-infra`, Platform, Identity, Agenda, Documents, Clinical, Billing, Gateway, frontend ni recursos vivos del laboratorio. Las brechas de otros servicios se documentan y comunican, no se corrigen unilateralmente.
