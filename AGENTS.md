# AGENTS.md — Business Intelligence (saas-bi)

## 1. Propósito, autoridad y estado de diseño

Servicio Business Intelligence de SaaS Vital, proyecto académico multitenant de clínicas (dos desarrolladores, plazo limitado, exclusivamente datos ficticios). Backend .NET 10. Este documento contiene reglas permanentes y el alcance acordado; no es un encargo de implementación ni autoriza crear repositorios, ramas o endpoints.

**Confirmado:** ocho KPI administrativos, API Composition REST sobre agregados autorizados de servicios propietarios, sin lectura directa de sus bases. BI combina, normaliza y transforma; no es propietario de datos clínicos, cuentas, citas, documentos ni cobros.

**Propuesta, no ratificación:** implementación ASP.NET Core stateless, sin persistencia propia, con Vertical Slices ligeras y clientes/adaptadores HTTP por proveedor. La estructura interna, autenticación delegada, DTO públicos, fórmulas/filtros precisos y fases de implementación deben conciliarse en el chat de BI. No dar por aprobados BI-00/BI-01 u otros incrementos ni asumir que existe el repositorio. El nombre `saas-bi` es el previsto para este documento; confirmar el nombre real antes de instalarlo.

Antes de editar, leer README, ADR, política Git/CI, OpenAPI vigente, contratos reales de proveedores, documentación del incremento y cualquier instrucción de subdirectorio aplicable, si existen. Identificar documentos ausentes; no inventar contenidos ni crear infraestructura por el mero hecho de faltar documentación. Distinguir confirmado, propuesta, pendiente y evidencia. El usuario ratifica decisiones; ChatGPT coordina y puede auditar; el agente ejecuta solo el alcance autorizado. No convertir SHA, estado de PR, métricas de CI ni datos de laboratorio en constantes o reglas permanentes. Un contrato candidato no autoriza implementar una interfaz.

## 2. Alcance funcional: CU-16, ocho KPI

| Actor | Indicador | Fuente propietaria |
|---|---|---|
| SuperAdmin | Clínicas por estado | Platform |
| SuperAdmin | Ocupación de planes | Platform + Identity |
| SuperAdmin | Actividad de citas | Agenda |
| SuperAdmin | Consumo documental | Document |
| AdminClinica | Actividad de agenda | Agenda |
| AdminClinica | Consultas realizadas | Clinical |
| AdminClinica | Cobros registrados | Billing |
| AdminClinica | Estado de cortes | Billing |

No ampliar los indicadores sin decisión explícita. No confundir CU-16 con gráficas clínicas CU-09 ni con monitoreo de infraestructura. SuperAdmin recibe agregados administrativos globales autorizados; AdminClinica recibe exclusivamente agregados de su clínica. No exponer pacientes, expedientes, notas, diagnósticos, adjuntos, credenciales ni datos identificativos clínicos. Las consultas realizadas cuentan **atenciones finalizadas**, no citas atendidas ni notas cerradas. Billing de pacientes no es facturación SaaS.

Usar calendario GMT-6 fijo para evaluación y periodos según acuerdo del proyecto. Capturar un instante explícito por evaluación (`TimeProvider`); no depender de zona horaria del host. Conciliar límites de intervalos y filtros con proveedores antes de implementarlos; no asignar periodicidad ni fórmula de negocio sin ratificación. No transformar una clínica ACTIVA comercialmente vencida en SUSPENDIDA: el estado operativo y el acceso efectivo son conceptos distintos.

## 3. Contratos y composición

Fuentes propietarias calculan sus agregados en su propia persistencia; BI accede exclusivamente mediante contratos de servicio explícitos. No hacer joins, SQL, compartir DbContext, entidades, FK ni credenciales de DB de Platform, Identity, Agenda, Clinical, Document, Billing o Prescription. No replicar expedientes ni poblar almacenes analíticos preventivos.

Platform ya ofrece los contratos siguientes, que deben verificarse en la revisión vigente de `maverick0322/saas-platform` antes de consumirlos:

- `GET /v1/bi/aggregates/tenants-by-state`, `kpiKey=platform.tenants_by_operational_state`.
- `GET /v1/bi/aggregates/contracted-capacity`, `kpiKey=platform.contracted_capacity`.

Ambos protegidos mediante SUPER_ADMIN. Referencias: `docs/contracts/openapi/platform-admin.v1.yaml`, `docs/PLAT-07-PLANS-VALIDITY.md`. No considerar que los agregados de los demás servicios existen hasta inspeccionar su contrato e implementación real; solicitar a sus propietarios únicamente los datos mínimos faltantes. No inventar URLs, nombres de variables, tipos o campos para completar un adaptador.

Para ocupación: Platform aporta cuota efectiva por tenant y plan; Identity aporta cuentas habilitadas (no sesiones conectadas). No sustituir cuota efectiva por capacidad máxima del plan. `totalEffectiveMaxActiveAccounts` de Platform incluye cuotas positivas de todos los tenants; `byPlan` solo incluye tenants con plan asignado. Una cuota sin plan no equivale a suscripción vigente. Conciliar numerador, denominador, universo de tenants, criterios de vigencia y filtros antes de calcular el indicador; no sumar porcentajes ni promediar ratios sin justificar la fórmula. Conservar y reportar faltantes, cuota no aplicable y anomalías; no dividir entre cero, truncar o fabricar datos para mostrar una métrica. La ocupación final pertenece a BI, no a Platform.

Sobre de respuesta acordado: `kpiKey`, `status`, `data`, `evaluatedAt` en GMT-6. Estados:
- `AVAILABLE`: dato acreditado; cero es un resultado legítimo cuando la fuente realmente lo acredita.
- `UNAVAILABLE`: dependencia, transporte, autorización interservicio, timeout o contrato impide calcular; no devolver cero ni reutilizar un valor anterior como si fuera actual.
- `NOT_APPLICABLE`: condición de negocio acreditada que determina que el indicador no aplica (p. ej., Billing no utilizado); nunca inferirlo de un error o lista vacía.

Preservar la política de acceso: una solicitud de usuario no autorizado se rechaza, no se disfraza como KPI no disponible. Ante fallo de una fuente de un KPI compuesto, no publicar una cifra aparentemente completa. La forma exacta de representar datos parciales y los códigos HTTP del panel requieren contrato ratificado. Un HTTP 503 de un proveedor es indisponibilidad, no cero. No añadir indicadores, almacenamiento, endpoints o métricas derivadas sin necesidad autorizada.

## 4. Seguridad multitenant e interservicio

Identity es autoridad de cuentas/sesiones/roles; Platform de estado operativo, vigencia y acceso efectivo; cada propietario de fuente autoriza sus propios recursos. `may_authenticate` de Platform representa acceso efectivo, no solo estado ACTIVA. Gateway no sustituye la autorización de BI ni de los proveedores.

Validar JWT de Identity según contrato RS256 vigente, firma, algoritmo, issuer/audience, expiración, sujeto, rol y ámbito de tenant. No copiar clave privada de firma. SuperAdmin no tiene ámbito de clínica arbitrario ni acceso clínico; AdminClinica se restringe a su tenant autenticado. Nunca confiar en tenant_id, rol o usuario suministrado como header/parámetro sin autorización. Rechazar discrepancias de ámbito antes de consultar fuentes. UUID no reemplaza autorización. Propagar identidad/tenant de forma explícita según contrato aprobado; la delegación de JWT o credencial de servicio son mecanismos a conciliar, no una decisión implícita. No utilizar credencial de SuperAdmin para eludir permisos de AdminClinica. No construir un oráculo de autorización global.

Transporte TLS en canales acordados; verificar cadena, SAN/DNS y vigencia, sin fallback inseguro ni callbacks permisivos. Credenciales exclusivas por relación/propósito, provistas externamente y sin reutilizar claves históricas. No introducir mTLS, PKI dinámica o gestión de secretos avanzada sin autorización. No exponer endpoints internos de proveedores a clientes por iniciativa propia. Fallo cerrado ante dependencia de autorización indisponible. Preservar separación de datos en lectura y composición, incluidos errores y logs.

No guardar secretos, JWT, DSN, metadata completa o datos clínicos en repositorio, imágenes, logs, pruebas o respuestas. Usar datos sintéticos. Logging estructurado con `ILogger<T>`, eventos acotados, correlación y latencia, niveles Warning/Error/Critical según impacto; no volcar payloads de fuentes. Diferenciar error técnico, rechazo de autorización y ausencia de datos. No afirmar auditoría durable a partir de logging.

## 5. Arquitectura y principios obligatorios

- **KISS/YAGNI:** una API mínima que compone ocho KPI, no una plataforma analítica general. No introducir persistencia, caché, brokers, scheduler, proyecciones asíncronas, ETL, Data Warehouse, Medallion, OLAP, event sourcing ni CQRS distribuido sin necesidad aprobada. La propuesta stateless no es autorización para crear su estructura antes del encargo.
- **SOLID, alta cohesión/bajo acoplamiento:** agrupar cada indicador/caso de uso, separar integración de transformación y autorización, abstraer proveedores reales y necesidades concretas de test. No imponer una interfaz por clase, capas de dominio ficticias ni un framework de mediación. Preferir capacidades nativas ASP.NET Core/.NET 10. Justificar paquetes y decisiones de arquitectura.
- **DRY:** centralizar reglas de composición y traducción de fallos que realmente se compartan. No crear utilidades globales heterogéneas ni duplicar reglas de negocio de propietarios. Distinguir DTO de proveedor y modelo de salida para evitar acoplamiento accidental.
- **Clean Code:** funciones acotadas, nombres claros, guard clauses, anidamiento superficial, dependencias explícitas, sin código muerto. Complejidad ciclomática orientativa <= 10; justificar excepciones y no fragmentar artificialmente. Comentarios para decisiones no evidentes.
- **Excepciones/cancelación:** capturar fallos específicos en los límites para clasificarlos, de más específico a general; propagar cancelación explícita (`OperationCanceledException`). No ocultar indisponibilidad, no reintentar ciegamente ni devolver éxito falso. Usar `CancellationToken` en E/S, `using`/`await using` y disponer respuestas/streams y recursos propios.
- **Clientes HTTP:** utilizar clientes configurados y reutilizables (p. ej., `IHttpClientFactory` si se adopta), timeouts acotados, límites de payload y concurrencia acordes al laboratorio. Paralelizar consultas independientes solo si está justificado, sin fan-out ilimitado ni ocultar fallos. No introducir circuit breaker o políticas de retry preventivas; si se requieren, justificar presupuesto temporal e idempotencia.
- **Mantenibilidad:** contratos explícitos/versionados, proyecciones mínimas, pruebas de contrato y errores estables; evitar copiar entidades de otros repositorios. No cambiar proveedores directamente como consecuencia de un encargo de BI.
- **Recursos:** ejecución local con .NET 10 y Docker, sin exigir K3s para pruebas. Imagen multietapa SDK/runtime y no root según política que se ratifique. Health checks con alcance explícito; no afirmar que todos los proveedores están disponibles a partir de una sonda de proceso.

## 6. Pruebas y evidencia de aceptación

Probar lógica de composición con datos sintéticos y tiempo controlado. Cobertura proporcional: los ocho indicadores, casos cero/indisponible/no aplica, periodos y límites, discrepancias de universo, cuota ausente/cero, varios tenants/planes, payload inválido, fuente faltante, timeout/cancelación, respuestas no autorizadas. Probar acceso por rol, tenant, parámetros manipulados, no filtración cruzada en agregados, denegación antes de consultar fuentes y ausencia de datos clínicos en respuestas/logs.

Usar pruebas HTTP reales del host cuando exista, dobles controlados de proveedores y pruebas de contratos/serialización. No presentar dobles como integración viva; acreditar comunicación real con proveedores y TLS cuando el encargo lo requiera. No introducir Testcontainers/PostgreSQL solo por copiar las pruebas de Platform: BI no tiene necesidad de DB propia demostrada. No relajar autorizaciones ni borrar tests para conseguir PASS.

Según el estado del repositorio y el encargo, ejecutar restore, build Release, suite completa, Docker build, health checks y `git diff --check`; respetar workflow vigente si existe. Registrar comandos, conteos, advertencias/errores y omisiones. Si el repo está todavía en diseño no inventar builds, CI, tests o artefactos. Diferenciar inspección estática, validación local, CI remoto, publicación e integración real.

## 7. Git, CI/CD y protocolo de agentes

Adoptar el flujo del proyecto cuando se confirme el repositorio y su política: feature/* desde develop -> PR a develop -> checks -> PR a main -> publicación GHCR -> digest declarado en saas-infra por PR -> Argo CD/K3s. Respetar las reglas reales del repo, no inventar workflows, rulesets o ramas existentes. No duplicar workflows en saas-infra. PR con mínimo privilegio `contents: read`; publicación con `packages: write` solo en el job autorizado desde main.

1. Inspeccionar repositorio, rama, HEAD, estado y contratos; si el repo no existe o no es accesible, informar y no crearlo sin autorización. No sobrescribir cambios ajenos ni cambiar rama con trabajo sin resolver.
2. Presentar alcance, archivos previstos, riesgos y pendientes. Para tareas de diseño, entregar propuesta y esperar ratificación antes de ejecutar; para implementación ya autorizada, no pedir aprobación de decisiones triviales nuevamente.
3. Trabajar solo en el incremento y rama autorizados; no implementar nuevos KPI, endpoints de otros servicios, infraestructura ni arquitectura candidata por iniciativa propia.
4. Revisar diff, dependencias, seguridad y pruebas; limpiar solo recursos temporales propios. Documentar contrato y límites de evidencia.
5. Entregar dictamen verificable, estado Git/SHA cuando exista, archivos, comandos, resultados y bloqueos. Commit local solo si autorizado; no mezclar cambios ajenos.
6. No hacer push, PR, merge, force push, promoción, publicación, deploy, cambios de rulesets, creación de repositorios, modificaciones de otros repositorios o infraestructura viva sin autorización expresa. No usar otro agente para eludir límites.
7. Ante conflicto de contratos o decisiones pendientes, detener la parte afectada y preservar avance independiente autorizado. No inventar datos, contratos, decisiones, métricas o resultados de CI.

Este documento no ratifica la arquitectura interna de BI ni autoriza ningún incremento. El encargo concreto debe suministrarse por separado.
