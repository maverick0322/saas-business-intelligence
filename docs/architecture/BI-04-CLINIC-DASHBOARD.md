# BI-04 — Dashboard de AdminClinica (`GET /v1/bi/clinic/dashboard`) y Aplicabilidad de Billing (`BI-D07-BILLING`)

- **Estado:** Implementación y validación local de BI-04 (los 8 KPI de CU-16 implementados localmente en BI; integración viva consolidada en clúster pendiente para BI-05).

## 1. Resolución de BI-D07-BILLING (Platform ↔ Billing)

- **Fuente autoritativa (`saas-platform`):** `Tenant.UsesBilling` (`uses_billing` en PostgreSQL, `false` por defecto para nuevas clínicas, independiente del plan contratado). Deshabilitar Billing no elimina datos históricos en Billing.
- **Administración:** `PUT /v1/tenants/{tenantId}/billing-applicability` (exclusivo `SUPER_ADMIN`, con `X-Expected-Tenant-Version` y `X-Tenant-Version`).
- **Contrato gRPC (`platform_identity.proto`):** `GetTenantAccessStateResponse` incorpora `optional bool uses_billing = 8;`.
- **Consumidor (`saas-billing`):** `GrpcTenantBillingAccessAdapter` consulta `TenantAccessService.GetTenantAccessState` sobre TLS con `x-internal-service-key`.
  - Si `!response.HasUsesBilling`, o `tenant_id` no coincide, o Platform devuelve `Unavailable`/`DeadlineExceeded`, Billing falla cerrado como `DependencyUnavailable` (`503`), **nunca** asumiendo `UsesBilling = false`.
  - En entorno `Production`, `Platform:Mode` debe ser `Grpc` (prohibido fallback a catálogo local).

## 2. Endpoint implementado en BI (`GET /v1/bi/clinic/dashboard`)

- **Ruta:** `GET /v1/bi/clinic/dashboard`
- **Activación:** Mapeado únicamente cuando `BiApi:Enabled = true` (`false` por defecto).
- **Seguridad:** JWT Bearer RS256 (`BiAuthPolicies.AdminClinica`: `ADMIN_CLINICA` con `tenant_id` UUID válido) + revalidación efectiva única por petición (`GET /v1/auth/me`). El tenant se deriva exclusivamente del contexto autenticado; cualquier header o parámetro de ruta/query suministrado por el cliente es ignorado.
- **Parámetros opcionales:** `fromDateGmt6` y `toDateGmt6` (`yyyy-MM-dd`, ambos presentes o ambos ausentes, sin duplicados).

## 3. Cuatro indicadores ordenados de AdminClinica

| Orden | `kpiKey` público BI | Fuente propietaria | Ruta consumida | Semántica clave |
|---|---|---|---|---|
| 1 | `agenda.clinic_activity` | Agenda (`9d53959f`) | `GET /v1/metrics/clinic/activity` | Citas de la clínica por los 6 estados cerrados (`ScheduledStartUtc` en GMT-6). |
| 2 | `clinical.completed_encounters` | Clinical (`5f1a4640`) | `GET /v1/metrics/clinic/encounters` | Exclusivamente atenciones `FINALIZADA` por `EndedAtUtc` y atribución histórica por especialista (`bySpecialist`). |
| 3 | `billing.clinic_payments` | Billing (`feature/billing-bi-metrics`) | `GET /v1/metrics/clinic/payments` | Cobros en MXN (`decimal`), cantidad, desglose por método (`EFECTIVO`, `TARJETA`, `TRANSFERENCIA`) y por especialista (`PaidAtUtc`). `NOT_APPLICABLE` (`data: null`) cuando `UsesBilling == false` acreditado. |
| 4 | `billing.clinic_cuts` | Billing (`feature/billing-bi-metrics`) | `GET /v1/metrics/clinic/cuts` | Conteo e importes MXN (`decimal`) de cortes por estado `PREPARADO`, `OBSERVADO`, `CONFIRMADO`. `NOT_APPLICABLE` (`data: null`) cuando `UsesBilling == false` acreditado. |

## 4. Configuración requerida para integración futura

En `saas-business-intelligence` (`BiApi:Enabled=true`):
- `Providers:Identity:BaseUrl`, `Providers:Platform:BaseUrl`, `Providers:Agenda:BaseUrl`, `Providers:Documents:BaseUrl`, `Providers:Clinical:BaseUrl`, `Providers:Billing:BaseUrl` (todos `https://` obligatorios).

En `saas-billing` (entorno `Production`):
- `Platform:Mode = "Grpc"`, `Platform:GrpcAddress = "https://..."`, `Platform:InternalServiceKey` (o `InternalServiceKeyFilePath`, >= 32 bytes UTF-8) y `Platform:ServerCaCertificatePath` cuando aplique CA interna.
