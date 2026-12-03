# BI-00 — Diseño Consolidado de Business Intelligence

- **Dictamen de diseño:** `BI00_DESIGN_APPROVED_WITH_CONDITIONS`
- **Repositorio:** `maverick0322/saas-business-intelligence`
- **Estado:** Diseño aprobado con condiciones de integración; implementación técnica inicial en curso (BI-01).

## 1. Decisiones arquitectónicas aprobadas

- **Plataforma:** .NET 10 / ASP.NET Core.
- **Arquitectura interna:** Vertical Slice Architecture ligera ([ADR-0001](../adr/ADR-0001-vertical-slice-bi.md)).
- **Naturaleza del servicio:** stateless, sin base de datos propia ni lectura directa de bases de otros microservicios.
- **Patrón de integración:** API Composition REST sobre agregados autorizados de los servicios propietarios.
- **Separación de modelos:** contratos externos de proveedores, lógica de transformación/cálculo y modelos de respuesta pública de BI desacoplados.
- **Clientes HTTP:** clientes tipados mediante `IHttpClientFactory` con timeouts acotados y consultas concurrentes acotadas (en incrementos posteriores).
- **Exclusiones explícitas:** prohibido introducir EF Core, Npgsql, PostgreSQL, Redis, RabbitMQ, MediatR, ETL, Data Warehouse, Medallion, CQRS distribuido o persistencia preventiva.

## 2. Alcance funcional congelado (CU-16: ocho KPI)

Endpoints públicos previstos para incrementos posteriores:
- `GET /v1/bi/platform/dashboard` (`SUPER_ADMIN`)
- `GET /v1/bi/clinic/dashboard` (`ADMIN_CLINICA`)

| # | Panel | KPI | Fuente propietaria | Regla semántica clave |
|---|---|---|---|---|
| 1 | SuperAdmin | Clínicas por estado | Platform | Estado operativo actual (`PENDIENTE_ADMIN`, `ACTIVA`, `SUSPENDIDA`); distinguir estado operativo, vigencia comercial y acceso efectivo (`mayAuthenticate`). |
| 2 | SuperAdmin | Ocupación de planes | Platform + Identity | Combinar cuentas habilitadas (Identity) con cuotas efectivas de universos compatibles (Platform); nunca sustituir por capacidad máxima general del plan. |
| 3 | SuperAdmin | Actividad de citas | Agenda | Conteos por clínica, periodo y estado; una cita completada no acredita atención finalizada. |
| 4 | SuperAdmin | Consumo documental | Documents | Cantidad y volumen por clínica con unidad explícita; sin descargar archivos. |
| 5 | AdminClinica | Actividad de agenda | Agenda | Estados de citas dentro del tenant autenticado. |
| 6 | AdminClinica | Consultas realizadas | Clinical | Exclusivamente **atenciones finalizadas** por especialista y periodo; no citas atendidas ni notas cerradas. |
| 7 | AdminClinica | Cobros registrados | Billing | Importes en MXN con `decimal`, por especialista, método y periodo; no es facturación SaaS. |
| 8 | AdminClinica | Estado de cortes | Billing | Conteo y monto por estado (`PREPARADO`, `OBSERVADO`, `CONFIRMADO`). |

## 3. Reglas de composición, tiempo y sobre uniforme

- **Sobre uniforme obligatorio de cada KPI:**
  - `kpiKey`: identificador estable del indicador.
  - `status`: `AVAILABLE`, `UNAVAILABLE` o `NOT_APPLICABLE`.
  - `data`: carga útil del indicador (`null` cuando `status != AVAILABLE`, salvo cambio expresamente aprobado).
  - `evaluatedAt`: instante de evaluación en **GMT-6 fijo** (ISO 8601 con offset `-06:00`), controlado mediante `TimeProvider`.
- **Semántica de estados:**
  - `AVAILABLE`: datos válidos y cobertura suficiente; cero es legítimo solo si la fuente acredita ausencia real de registros.
  - `UNAVAILABLE`: fallo de origen, timeout, transporte, autorización interservicio, contrato incompatible o cobertura insuficiente. Un fallo de origen o HTTP 503 nunca debe producir una métrica con valor cero.
  - `NOT_APPLICABLE`: condición de negocio acreditada por la fuente autorizada (p. ej., Billing no aplicable); nunca inferirlo de un error o lista vacía.
- **Tolerancia a fallos parciales:** el fallo de datos de un KPI independiente no impide entregar los demás KPI del panel mientras la solicitud siga autorizada.

## 4. Seguridad

- **Autenticación:** JWT Bearer **RS256** emitido exclusivamente por Identity (`IDENTITY-SEC-01`, clave pública RSA >= 2048 bits, `iss=saas-identity`, `aud=vital-saas`, `ClockSkew=30s`, `MapInboundClaims=false`).
- **Autorización por rol y ámbito:**
  - `SUPER_ADMIN`: sin `tenant_id`, acceso exclusivo al dashboard global.
  - `ADMIN_CLINICA`: con UUID de tenant válido, restringido a su clínica autenticada.
  - `ESPECIALISTA` y `AUXILIAR`: no autorizados para CU-16.
- **Propagación:** propagación controlada del JWT original hacia proveedores internos autorizados, desactivando redirecciones inseguras y sin elevar privilegios.
- **Fallo cerrado:** cualquier fallo de validación de identidad, vigencia efectiva o discrepancia de ámbito rechaza la solicitud completa.

## 5. Contratos propietarios acreditados y brechas pendientes

### Contratos acreditados en Platform (a verificar revisión vigente antes de consumir)
- `GET /v1/bi/aggregates/tenants-by-state` (`kpiKey=platform.tenants_by_operational_state`).
- `GET /v1/bi/aggregates/contracted-capacity` (`kpiKey=platform.contracted_capacity`).

### Brechas registradas (pendientes de contrato/implementación en servicios propietarios)
No se inventan contratos definitivos para resolver estos pendientes; su acreditación es requisito previo a la integración en BI-02..BI-05:

- **Identity:** agregado global de cuentas habilitadas por tenant (no usar `/v1/staff` como sustituto).
- **Agenda:** desglose global de citas por tenant y cobertura en `/v1/metrics/platform/activity`.
- **Documents:** desglose documental por clínica y unidad explícita en `/v1/metrics/platform/consumption`.
- **Billing:** desglose de cobros por especialista y monto de cortes `PREPARADO` en `/v1/metrics/clinic/payments` y `/v1/metrics/clinic/cuts`.
- **Clinical:** ya dispone de `GET /v1/metrics/clinic/encounters` (`COMPLETED_ENCOUNTERS`), pero `ClinicEncountersKpiData` contiene únicamente el total `CompletedEncounters`; el desglose por especialista permanece pendiente.
- **Transversal:** cobertura explícita de universos de tenants, verificación de autorización/vigencia efectiva (`GET /v1/auth/me` o equivalente) y fuente autoritativa de aplicabilidad de Billing.

## 6. Roadmap aprobado

| Incremento | Alcance | Estado |
|---|---|---|
| **BI-00** | Diseño, reglas semánticas, seguridad y conciliación de brechas | Cerrado (`BI00_DESIGN_APPROVED_WITH_CONDITIONS`) |
| **BI-01** | Base técnica, solución `.NET 10`, probes `process-only`, pruebas, Docker, CI/CD y documentación | Cerrado (`BI01_COMPLETE_PASS`) |
| **BI-02** | Seguridad JWT RS256, clientes HTTP tipados, composición y manejo de fallos con pruebas controladas | Cerrado |
| **BI-03** | Implementación de los cuatro KPI de SuperAdmin (`GET /v1/bi/platform/dashboard`) | Cerrado |
| **BI-04** | Implementación de los cuatro KPI de AdminClinica (`GET /v1/bi/clinic/dashboard`) y `BI-D07-BILLING` | En ejecución (validación local) |
| **BI-05** | Integración real con proveedores, auditoría, publicación GHCR y handoff a `saas-infra` | Pendiente |
