# BI-03 — Dashboard de SuperAdmin (`GET /v1/bi/platform/dashboard`)

- **Estado:** Implementación y validación local de BI-03 (CU-16 permanece incompleto hasta implementar BI-04 AdminClinica e integración consolidada BI-05).
- **Dependencias previas cerradas:** BI-00 (`BI00_DESIGN_APPROVED_WITH_CONDITIONS`), BI-01 (`BI01_COMPLETE_PASS`), BI-02 y `BI_PROVIDERS01_INTEGRATION_PASS_WITH_CONDITIONS`.

## 1. Endpoint implementado

- **Ruta:** `GET /v1/bi/platform/dashboard`
- **Activación:** Mapeado únicamente cuando `BiApi:Enabled = true` (`false` por defecto).
- **Seguridad:** JWT Bearer RS256 (`BiAuthPolicies.SuperAdmin`: rol cerrado `SUPER_ADMIN` sin claim `tenant_id`) + revalidación efectiva única por petición mediante `GET /v1/auth/me` antes de consultar fuentes de métricas.
- **Parámetros opcionales:** `fromDateGmt6` y `toDateGmt6` (ambos presentes o ambos ausentes, formato estricto `yyyy-MM-dd`, `fromDateGmt6 <= toDateGmt6`, sin duplicados).

## 2. Contratos propietarios y revisiones exactas consultadas

| Servicio | Rama / Commit acreditado | Endpoint consumido | `kpiKey` propietario |
|---|---|---|---|
| **Platform** (`maverick0322/saas-platform`) | `develop` / `0c44fcfe02d859f62335a5e34f33f640602872bf` | `GET /v1/bi/aggregates/tenants-by-state` | `platform.tenants_by_operational_state` |
| **Platform** (`maverick0322/saas-platform`) | `develop` / `0c44fcfe02d859f62335a5e34f33f640602872bf` | `GET /v1/bi/aggregates/contracted-capacity` | `platform.contracted_capacity` |
| **Identity** (`Eugene1805/saas-identity`) | `main` / `8004faaf531d8f8bd23c9c5fd99923a6ac316bf5` | `GET /v1/metrics/platform/enabled-accounts` | `ENABLED_ACCOUNTS_BY_TENANT` |
| **Agenda** (`Eugene1805/saas-agenda`) | `main` / `9d53959ff63f3a965123d9016dc9bcaf3e565b20` | `GET /v1/metrics/platform/activity` | `APPOINTMENT_ACTIVITY` |
| **Documents** (`Eugene1805/saas-documents`) | `main` / `63ffb4617736635982c01ff021b289f9a051987b` | `GET /v1/metrics/platform/consumption` | `DOCUMENT_CONSUMPTION` |

## 3. Modelos públicos, orden obligatorio de KPI y unidades

`PlatformDashboardResponse` devuelve `evaluatedAtGmt6` (GMT-6 fijo `-06:00`), `period` (`null` sin filtro o `{ fromDateGmt6, toDateGmt6 }`) e `indicators` con exactamente cuatro sobres ordenados:

1. `platform.tenants_by_operational_state` (`TenantsByStateKpiData`: `totalTenants`, `byOperationalState[]`) — instantánea actual, ignora filtros temporales.
2. `bi.plan_occupancy` (`PlanOccupancyKpiData`: `eligibleClinics`, `enabledAccounts`, `effectiveCapacity`, `occupancyPercentage`, `byPlan[]`) — instantánea actual, ignora filtros temporales.
3. `agenda.platform_appointments_activity` (`PlatformAppointmentsActivityKpiData`: `total`, `byStatus` con los 6 estados cerrados, `byTenant[]` con `tenantId`, `tenantName`, `total`, `byStatus`) — filtra sobre `ScheduledStartUtc` por estado actual.
4. `documents.platform_consumption` (`PlatformDocumentConsumptionKpiData`: `totalDocuments`, `totalSizeKb`, `byTenant[]` con `tenantId`, `tenantName`, `totalDocuments`, `totalSizeKb`) — filtra sobre `UploadedAtUtc`. `totalSizeKb` conserva la unidad binaria KiB (`ceil(bytes / 1024)`, mínimo `1` KiB por documento) del contrato propietario sin convertirla ni confundirla con uso físico en disco.

## 4. Política de elegibilidad comercial (propuesta aplicada, pendiente de ratificación definitiva)

Para `bi.plan_occupancy`, una clínica del catálogo de Platform es comercialmente elegible cuando cumple todas las condiciones:
- `hasPlan == true` y `planId` UUID válido no vacío.
- `commercialValidityStatus == "VALID"` (calendario GMT-6 `[ValidFrom, ValidUntil)`).
- `hasApplicableQuota == true` y `effectiveMaxActiveAccounts > 0`.

Incluye clínicas en estado `SUSPENDIDA` cuando cumplen las condiciones comerciales anteriores y **no** filtra por `mayAuthenticate`. Excluye clínicas sin plan, sin cuota aplicable, `NOT_STARTED` o `EXPIRED`.

**Fórmula:**
- Global: `100 * sum(enabledAccounts de clínicas elegibles) / sum(effectiveMaxActiveAccounts de clínicas elegibles)` en aritmética `decimal` (`MidpointRounding.AwayFromZero` a 2 decimales), sin promediar ratios ni truncar valores >100%.
- Por plan: mismo cálculo ponderado agrupado por `planId`.
- Si 0 clínicas elegibles: `status = "NOT_APPLICABLE"`, `data = null`.
- Si existen clínicas elegibles pero falta cobertura o fila en Identity: `status = "UNAVAILABLE"`, `data = null`.

## 5. Conciliación de cobertura, dependencias y limitaciones (BI-D07 / BIP-F03)

- Identity, Agenda y Documents declaran `coverage.source = "CONFIGURED_TENANT_DATABASES"` y `coverage.isAuthoritativeGlobal = false`.
- BI valida estructura, UUIDs únicos sin intersección entre `coveredTenantIds` y `unavailableTenantIds`, `unavailableTenantIds.Count == 0`, correspondencia exacta con `data.byTenant`, ausencia de tenants desconocidos respecto a Platform y cobertura completa del universo requerido:
  - **Ocupación (`bi.plan_occupancy`):** exige cobertura de todas las clínicas comercialmente elegibles.
  - **Agenda y Documents:** utilizan conservadoramente el catálogo completo de Platform (incluyendo `SUSPENDIDA` y `PENDIENTE_ADMIN`). Si alguna base configurada falta o es indisponible (`NO_CONFIGURED_TENANT_DATABASES` / `ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE`), el KPI devuelve `UNAVAILABLE` y nunca `0`.
- **Reutilización y concurrencia por petición:** `GET /v1/bi/aggregates/contracted-capacity` se ejecuta como máximo una vez por petición (`Lazy<Task<...>>` local a la solicitud, sin caché global) y un `SemaphoreSlim(4, 4)` acota a 4 las llamadas de métricas concurrentes activas.
- **Independencia y fallo cerrado:** si `contracted-capacity` falla técnicamente, KPI 02, 03 y 04 devuelven `UNAVAILABLE` mientras KPI 01 (`tenants-by-state`) permanece independiente. Si cualquier proveedor devuelve `401` o `403`, se rechaza el dashboard completo (`403 Forbidden`, `BI_PROVIDER_SECURITY_REJECTED`), incluso cuando existan 0 clínicas elegibles.

## 6. Configuración, códigos de error y respuestas HTTP

- `Providers` requiere URLs `https://` explícitas para `Identity`, `Platform`, `Agenda` y `Documents` cuando `BiApi:Enabled = true`.
- HTTP: `400` (`BI_INVALID_PERIOD`), `401` (JWT inválido o Identity `401`), `403` (rol no `SUPER_ADMIN`, cuenta inactiva/discrepancia o rechazo `401/403` de proveedor), `503` (Identity `/v1/auth/me` indisponible), `200` (dashboard compuesto aunque uno o más KPI resulten `UNAVAILABLE` o `NOT_APPLICABLE`).
- Códigos internos estables por indisponibilidad/contrato: `BI_PLATFORM_UNAVAILABLE`, `BI_PLATFORM_INCOMPATIBLE_PAYLOAD`, `BI_IDENTITY_METRICS_UNAVAILABLE`, `BI_IDENTITY_METRICS_INCOMPATIBLE_PAYLOAD`, `BI_AGENDA_UNAVAILABLE`, `BI_AGENDA_INCOMPATIBLE_PAYLOAD`, `BI_DOCUMENTS_UNAVAILABLE`, `BI_DOCUMENTS_INCOMPATIBLE_PAYLOAD`.

## 7. Ejemplo sintético de respuesta `200 OK`

```json
{
  "evaluatedAtGmt6": "2026-12-02T23:30:00.0000000-06:00",
  "period": {
    "fromDateGmt6": "2026-11-01",
    "toDateGmt6": "2026-11-30"
  },
  "indicators": [
    {
      "kpiKey": "platform.tenants_by_operational_state",
      "status": "AVAILABLE",
      "data": {
        "totalTenants": 2,
        "byOperationalState": [
          { "operationalState": "ACTIVA", "count": 2 }
        ]
      },
      "evaluatedAt": "2026-12-02T23:30:00.0000000-06:00"
    },
    {
      "kpiKey": "bi.plan_occupancy",
      "status": "AVAILABLE",
      "data": {
        "eligibleClinics": 2,
        "enabledAccounts": 15,
        "effectiveCapacity": 20,
        "occupancyPercentage": 75.00,
        "byPlan": [
          {
            "planId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
            "planCode": "PRO",
            "planName": "Plan Pro",
            "eligibleClinics": 2,
            "enabledAccounts": 15,
            "effectiveCapacity": 20,
            "occupancyPercentage": 75.00
          }
        ]
      },
      "evaluatedAt": "2026-12-02T23:30:00.0000000-06:00"
    },
    {
      "kpiKey": "agenda.platform_appointments_activity",
      "status": "AVAILABLE",
      "data": {
        "total": 10,
        "byStatus": { "programada": 3, "confirmada": 2, "enCurso": 1, "completada": 3, "cancelada": 1, "noAsistio": 0 },
        "byTenant": []
      },
      "evaluatedAt": "2026-12-02T23:30:00.0000000-06:00"
    },
    {
      "kpiKey": "documents.platform_consumption",
      "status": "UNAVAILABLE",
      "data": null,
      "evaluatedAt": "2026-12-02T23:30:00.0000000-06:00"
    }
  ]
}
```

## 8. Alcance de pruebas y evidencia

Las pruebas unitarias y de integración HTTP de BI-03 utilizan dobles HTTP controlados basados en los contratos acreditados. Acreditan comportamiento local y contractual controlado, **no** constituyen integración viva contra los pods desplegados (reservada para BI-05).
