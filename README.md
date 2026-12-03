# SaaS Vital — Business Intelligence (`saas-business-intelligence`)

Microservicio de Business Intelligence (BI) de **SaaS Vital**, encargado de componer los ocho indicadores administrativos de CU-16 mediante API Composition REST sobre agregados autorizados de los servicios propietarios.

## Propósito y arquitectura

- **Stack:** .NET 10 / ASP.NET Core.
- **Estilo arquitectónico:** Vertical Slice Architecture ligera ([ADR-0001](docs/adr/ADR-0001-vertical-slice-bi.md)).
- **Modelo de ejecución:** Servicio **stateless**, sin base de datos propia, caché distribuida, mensajería ni ETL.
- **Composición y seguridad:** API Composition REST con separación entre contratos de proveedores, transformación/cálculo y respuesta BI; validación JWT RS256 emitida exclusivamente por Identity y propagación controlada del token original en incrementos posteriores ([BI-00-DESIGN](docs/architecture/BI-00-DESIGN.md)).

## Alcance funcional congelado (CU-16)

El servicio implementará posteriormente exactamente ocho KPI administrativos:

| Panel | Indicador | Fuente propietaria |
|---|---|---|
| SuperAdmin (`GET /v1/bi/platform/dashboard`) | Clínicas por estado | Platform |
| SuperAdmin (`GET /v1/bi/platform/dashboard`) | Ocupación de planes | Platform + Identity |
| SuperAdmin (`GET /v1/bi/platform/dashboard`) | Actividad de citas | Agenda |
| SuperAdmin (`GET /v1/bi/platform/dashboard`) | Consumo documental | Documents |
| AdminClinica (`GET /v1/bi/clinic/dashboard`) | Actividad de agenda | Agenda |
| AdminClinica (`GET /v1/bi/clinic/dashboard`) | Consultas realizadas | Clinical |
| AdminClinica (`GET /v1/bi/clinic/dashboard`) | Cobros registrados | Billing |
| AdminClinica (`GET /v1/bi/clinic/dashboard`) | Estado de cortes | Billing |

> **Nota de estado actual (BI-03):** BI-00, BI-01 y BI-02 se encuentran cerrados. BI-03 implementa el endpoint `GET /v1/bi/platform/dashboard` (activo cuando `BiApi:Enabled=true`) con los cuatro KPI de SuperAdmin (`platform.tenants_by_operational_state`, `bi.plan_occupancy`, `agenda.platform_appointments_activity` y `documents.platform_consumption`), conciliación de cobertura y validación temporal estricta GMT-6 ([BI-03-PLATFORM-DASHBOARD](docs/architecture/BI-03-PLATFORM-DASHBOARD.md)). `BiApi:Enabled` permanece en `false` por defecto. CU-16 continúa incompleto hasta implementar el dashboard de AdminClinica (BI-04) y la integración consolidada (BI-05).

## Requisitos técnicos

- [.NET SDK 10.0](https://dotnet.microsoft.com/) (compatible con `global.json`: `10.0.100`, `rollForward: latestFeature`).
- [Docker](https://www.docker.com/) para construcción y verificación local del contenedor.

## Ejecución local

```bash
dotnet restore Saas.Bi.sln
dotnet build Saas.Bi.sln --configuration Release --no-restore
dotnet run --project src/Saas.Bi.Api/Saas.Bi.Api.csproj
```

Sondas técnicas disponibles (alcance `process-only`, sin dependencias remotas en BI-01):

- `GET /health/live`
- `GET /health/ready`

## Pruebas automatizadas

```bash
dotnet test Saas.Bi.sln --configuration Release --no-build --verbosity normal
```

Las pruebas en `tests/Saas.Bi.IntegrationTests` utilizan xUnit y `WebApplicationFactory<Program>` sobre el host real de `Saas.Bi.Api` para verificar arranque, sondas HTTP 200, alcance `process-only`, ausencia de endpoints de negocio ficticios y respuesta ante rutas inexistentes.

## Docker

Construcción y ejecución local en puerto interno `8080` con usuario no root:

```bash
docker build -t saas-bi-local:bi01 .
docker run -d --rm --name saas-bi-local -p 18080:8080 saas-bi-local:bi01
curl -fsS http://localhost:18080/health/live
curl -fsS http://localhost:18080/health/ready
docker exec saas-bi-local id -u
docker rm -f saas-bi-local
```

## Documentación relacionada

- [ADR-0001: Vertical Slice Architecture ligera](docs/adr/ADR-0001-vertical-slice-bi.md)
- [Diseño consolidado BI-00](docs/architecture/BI-00-DESIGN.md)
- [Seguridad y composición BI-02](docs/architecture/BI-02-SECURITY-COMPOSITION.md)
- [Dashboard SuperAdmin BI-03](docs/architecture/BI-03-PLATFORM-DASHBOARD.md)
- [OpenAPI v1 candidato](docs/contracts/openapi/bi.v1.candidate.yaml)
- [Convenciones Git y CI/CD](docs/engineering/GIT-CI-CD.md)
