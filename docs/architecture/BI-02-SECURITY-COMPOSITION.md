# BI-02 — Fundamentos de Seguridad y Composición API

- **Estado:** Implementación y validación local de BI-02 (sin endpoints públicos de dashboard todavía).
- **Dependencia previa:** BI-00 (`BI00_DESIGN_APPROVED_WITH_CONDITIONS`) y BI-01 (`BI01_COMPLETE_PASS`).

## 1. Activación funcional (`BiApi:Enabled`)

`Saas.Bi.Api` separa el modo técnico del futuro modo funcional mediante la configuración `BiApi:Enabled` (deshabilitada por defecto: `false`):

- **`BiApi:Enabled = false`:** conserva el comportamiento técnico de BI-01. Únicamente expone `/health/live` y `/health/ready` (`AllowAnonymous`, `scope: "process-only"`), sin requerir clave pública JWT ni URLs de proveedores.
- **`BiApi:Enabled = true`:** exige en el arranque una configuración válida de clave pública JWT RS256 (`Jwt:PublicKeyPem` o `Jwt:PublicKeyPemPath`, mutuamente excluyentes) y las URLs `https://` de `Providers:Identity` y `Providers:Platform`. No existe modo funcional con autenticación deshabilitada.

## 2. Autenticación JWT RS256 y contexto del actor

Implementado en `src/Saas.Bi.Api/Security/`:

- **Validación criptográfica (`JwtPublicKeyLoader`):**
  - Carga una única fuente PEM `SubjectPublicKeyInfo` (`BEGIN PUBLIC KEY`) con clave RSA `>= 2048` bits.
  - Rechaza en arranque cualquier clave privada, secreto HMAC (`Jwt:RefreshTokenHmacKey`), configuración heredada (`Jwt:SigningKey`), PEM inválido o configuración simultánea de `PublicKeyPem` y `PublicKeyPemPath`.
- **Validación estricta de claims (`JwtClaimsValidator`):**
  - Inspecciona el JSON firmado (`EncodedHeader` y `EncodedPayload`) para rechazar propiedades duplicadas o tipos JSON incorrectos.
  - Exige `alg = "RS256"`, `typ = "JWT"`, `iss = "saas-identity"`, `aud = "vital-saas"`, `MapInboundClaims = false`, `ClockSkew = 30s`, `RequireSignedTokens = true`, `RequireExpirationTime = true`.
  - Valida `sub` (UUID no vacío), `jti` (UUID no vacío), `email`, `full_name`, `role` cerrado (`SUPER_ADMIN`, `ADMIN_CLINICA`, `ESPECIALISTA`, `AUXILIAR`), `iat >= 0`, `iat == nbf`, `exp > iat`.
  - Exige ausencia total de `tenant_id` para `SUPER_ADMIN` y `tenant_id` UUID no vacío para roles clínicos.
- **Contexto de actor inmutable (`BiActorContext`):**
  - Almacena exclusivamente `AccountId`, `Role` y `TenantId` por solicitud.
  - Políticas de autorización: `BiSuperAdmin` (solo `SUPER_ADMIN` sin `tenant_id`) y `BiAdminClinica` (solo `ADMIN_CLINICA` con `tenant_id`). `ESPECIALISTA` y `AUXILIAR` reciben `403 Forbidden`.

## 3. Verificación de autorización efectiva (`GET /v1/auth/me`)

Implementado en `src/Saas.Bi.Api/Integrations/Identity/IdentityAuthorizationClient.cs`:

- Propaga exclusivamente el JWT Bearer original validado por solicitud (sin `DefaultRequestHeaders` compartidos).
- Deserializa únicamente `id`, `tenantId`, `role` y `active` de `AccountProfileDto` con validación explícita de presencia y tipo (sin valores predeterminados ante campos ausentes y sin persistir ni registrar datos de perfil).
- Contrasta `id == AccountId`, `role == Role`, `tenantId == TenantId` y `active == true`.
- Identity ya consulta a Platform (`MayAuthenticate`) durante `/v1/auth/me`; BI no duplica esa llamada ni reconstruye reglas comerciales.
- Clasificación:
  - Identity `401` → no autenticado (`401`).
  - Identity `403`, `404`, `active == false` o discrepancia de identidad/rol/ámbito → acceso denegado (`403`).
  - Identity `503`, timeout, error de transporte, respuesta excedida o payload incompatible → servicio no disponible (`503`).
- Se ejecuta **una sola vez por solicitud de dashboard**, antes de consultar proveedores, sin caché de autorizaciones.
- **Limitación documentada (`IDENTITY-SEC-01`):** `/v1/auth/me` valida cuenta activa, rol y acceso efectivo del tenant en tiempo real, pero no acredita revocación inmediata de cada access token tras `POST /v1/auth/logout` mientras el token siga vigente (`<= 15m + 30s`). No se introduce Redis ni blacklist en esta fase.

## 4. Transporte HTTP seguro y cliente de referencia de Platform

- `IHttpClientFactory` con `SocketsHttpHandler` (`AllowAutoRedirect = false`, `UseProxy = false`, `UseCookies = false`) y validación TLS estricta (`https://` obligatorio en `BiApi:Enabled = true`).
- Timeouts configurables (`1..30s`, default `5s`), tamaño máximo de respuesta acotado (`1024..5_242_880` bytes, default `1 MiB`), propagación de `CancellationToken` y diferenciación entre cancelación del solicitante (`OperationCanceledException` relanzada) y timeout propio de integración.
- `PlatformTenantsClient` consume `GET /v1/bi/aggregates/tenants-by-state` con DTOs separados del modelo público BI, acreditando el patrón de consumo sin exponer todavía el KPI público.

## 5. Sobre uniforme, periodos GMT-6 y coordinador de composición

- **Sobre KPI (`KpiEnvelope`):** `kpiKey`, `status` (`AVAILABLE`, `UNAVAILABLE`, `NOT_APPLICABLE`), `data` (`null` obligatorio cuando `status != AVAILABLE`) y `evaluatedAt` en GMT-6 fijo (`-06:00`).
- **Periodos (`DashboardPeriod`):** `fromDateGmt6` y `toDateGmt6` (ambos ausentes o ambos presentes, `YYYY-MM-DD`, `from <= to`), convertidos internamente al intervalo semiabierto `[StartInclusiveGmt6, EndExclusiveGmt6)` en GMT-6 fijo independiente de la zona horaria del host.
- **Coordinador (`BiDashboardCoordinator`):**
  1. Captura un instante coherente de evaluación con `TimeProvider` (sin afirmar atomicidad distribuida).
  2. Verifica autorización efectiva en Identity una vez antes de consultar fuentes.
  3. Ejecuta hasta 4 tareas KPI independientes de forma concurrente y acotada.
  4. Ante rechazo de seguridad (`401`/`403`) de cualquier proveedor, detiene y deniega el dashboard completo (fallo cerrado).
  5. Ante fallo de datos, timeout o contrato incompatible de un proveedor, marca únicamente ese indicador como `UNAVAILABLE` sin afectar a los demás indicadores independientes.

## 6. Revisiones interservicios consultadas y brechas actualizadas

- **`saas-gateway` (`900e79824b6a43f1125e3f40e662d04fd55b5ebd`):** `GatewayAuthentication.cs`, `JwtPublicKey.cs`, `JwtClaimsValidator.cs`.
- **`saas-platform` (`cb0ba865787d741fb5b990e05ef5c5c0287d6b71`):** `platform-admin.v1.yaml`, `BiAggregateModels.cs`, `BiAdminEndpoints.cs`.
- **`saas-identity`:** los cinco archivos contractuales (`IDENTITY-SEC-01-JWT-CONTRACT.md`, `AuthEndpoints.cs`, `AuthModels.cs`, `GetCurrentAccountUseCase.cs`, `AuthenticationPolicy.cs`) se inspeccionaron localmente en el clon en `263cc4ca8304f98c644c50249be8f49755ebdcc3`. Durante la auditoría independiente de BI-02 se compararon esos cinco archivos entre `263cc4ca8304f98c644c50249be8f49755ebdcc3` y `535407bf4df19d66bd7f6cb02a6e170ea68aec58`, confirmando idéntico SHA de contenido en ambas revisiones (verificación atribuida a la auditoría independiente; `535407b` no estaba descargada en el clon local).
- **Brecha actualizada de Clinical:** Clinical ya dispone de `GET /v1/metrics/clinic/encounters` con el indicador `COMPLETED_ENCOUNTERS`, pero su DTO `ClinicEncountersKpiData` contiene únicamente `CompletedEncounters` total; el desglose por especialista requerido por CU-16 permanece pendiente.
- Las integraciones reales de proveedores no se declaran operativas en ejecución hasta BI-05.
