# ADR-0001: Vertical Slice Architecture ligera para Business Intelligence

- **Estado:** Aprobado en BI-00 (`BI00_DESIGN_APPROVED_WITH_CONDITIONS`) e implementado estructuralmente en BI-01.
- **Contexto:** Microservicio `saas-business-intelligence` (.NET 10 / ASP.NET Core), proyecto académico multitenant de SaaS Vital.

## Contexto y problema

Business Intelligence tiene un alcance funcional acotado y cerrado: componer exactamente **ocho KPI administrativos** de CU-16 (cuatro para `SUPER_ADMIN` y cuatro para `ADMIN_CLINICA`) a partir de agregados REST autorizados de seis servicios propietarios (Platform, Identity, Agenda, Documents, Clinical y Billing), sin persistencia propia ni escritura sobre recursos de dominio.

Se requiere una arquitectura interna que:
1. Mantenga separación clara entre contratos externos de proveedores, lógica de transformación/composición y modelos de salida de BI.
2. Evite sobreingeniería, capas ceremoniales o dependencias innecesarias.
3. Permita incorporar de forma incremental seguridad JWT, clientes HTTP tipados y los dos dashboards en BI-02, BI-03 y BI-04 sin reestructurar la solución.

## Decisión

Adoptar **Vertical Slice Architecture ligera** dentro de un único proyecto ejecutable (`src/Saas.Bi.Api/`), con servicio **stateless** basado en **API Composition REST**:

- Organización futura por capacidades concretas dentro de `src/Saas.Bi.Api/` (`Features/`, `Integrations/`, `Security/`, `Composition/`), creadas únicamente cuando existan componentes reales que las justifiquen.
- Sin proyectos separados de Domain/Application/Infrastructure ni librerías de mediación (como MediatR).
- Sin base de datos propia, EF Core, Npgsql, caché distribuida ni mensajería.
- Pruebas de integración sobre el host real (`tests/Saas.Bi.IntegrationTests/`) y proyecto de pruebas unitarias (`tests/Saas.Bi.UnitTests/`) únicamente cuando exista lógica de cálculo pura que probar.

## Alternativas consideradas

1. **Clean Architecture multicapa (estilo `saas-clinical`):** descartada por sobreingeniería. Clinical administra entidades clínicas persistentes, reglas de ciclo de vida y gRPC interno; BI no posee entidades persistentes ni agregados propios que justifiquen cuatro proyectos separados.
2. **Arquitectura Hexagonal completa (estilo `saas-identity`):** descartada por innecesaria para un servicio stateless de composición REST de ocho indicadores.
3. **ETL / Data Warehouse / Medallion / CQRS distribuido:** descartado explícitamente en BI-00 por introducir complejidad operativa, duplicación de datos clínicos sensibles y persistencia preventiva fuera del alcance del proyecto.

## Consecuencias

- **Positivas:**
  - Baja fricción de mantenimiento para un equipo de dos desarrolladores.
  - Alta cohesión por indicador/caso de uso y bajo acoplamiento entre proveedores.
  - Arranque rápido, imagen Docker ligera y despliegue sencillo en Kubernetes/K3s.
- **Riesgos y mitigaciones:**
  - Riesgo de acoplamiento accidental a DTOs de proveedores: se mitiga exigiendo separación explícita entre contratos externos, transformación y contrato público de BI.
  - Riesgo de lógica duplicada entre slices: se mitiga compartiendo reglas transversales reales (sobre KPI, tiempo GMT-6, composición concurrente acotada y manejo de fallos) en componentes cohesionados sin crear abstracciones especulativas.
