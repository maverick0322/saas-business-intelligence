# Convenciones Git y CI/CD — Business Intelligence

## Flujo de ramas adoptado

El repositorio `maverick0322/saas-business-intelligence` sigue el flujo estándar de SaaS Vital:

- `main`: versión promovida y candidata a publicación en GHCR y despliegue declarativo.
- `develop`: rama de integración y validación continua.
- `feature/*`: ramas de trabajo creadas desde `develop`.

Flujo de promoción:

`feature/*` → `develop` → `main` → `GHCR` → `saas-infra` → `Argo CD` → `K3s`

- **Sincronización posterior a promociones (`main` → `develop`):** tras promover `develop` → `main` mediante *merge commit*, sincronizar `main` hacia `develop` mediante **merge commit** (no `squash`) para preservar la ascendencia y evitar divergencias.
- **Convención de commits:** `feat:`, `fix:`, `docs:`, `test:`, `ci:`, `chore:`, `refactor:`.
- **Restricciones:** prohibido `push` directo a ramas protegidas, `force push`, borrado de ramas protegidas o modificación de otros repositorios desde este flujo.

## Pipeline CI/CD definido en `.github/workflows/ci.yml`

El workflow [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) se dispara en `pull_request` y `push` hacia `develop` y `main`, con concurrencia por rama/workflow (`cancel-in-progress` únicamente en `pull_request`):

| Job | Nombre de check | Condición | Permisos | Alcance |
|---|---|---|---|---|
| `build-and-test` | `Build and test (.NET 10)` | Siempre | `contents: read` | Verifica compatibilidad del SDK con `global.json` (`dotnet --version`), restaura, compila en `Release` y ejecuta pruebas sobre `Saas.Bi.sln`. |
| `docker-build` | `Docker build verification` | `needs: build-and-test` | `contents: read` | Construye `ghcr.io/maverick0322/saas-business-intelligence:${GITHUB_SHA}` con metadatos OCI, valida `/health/live`, `/health/ready` y UID no root; en `push` a `main` guarda la imagen como artefacto temporal (`retention-days: 1`). |
| `publish-ghcr` | `Publish image to GHCR` | `needs: [build-and-test, docker-build]` y `push` a `refs/heads/main` | `packages: write` | Descarga y carga la **misma** imagen validada (sin reconstruir), inicia sesión en `ghcr.io` con `GITHUB_TOKEN`, publica `:${GITHUB_SHA}` (sin `latest`), registra referencia, digest inmutable y SHA de origen en `GITHUB_STEP_SUMMARY`, y cierra sesión. |

Controles de seguridad y compatibilidad GitOps:
- Acciones oficiales fijadas por SHA completo verificable (`actions/checkout`, `actions/setup-dotnet`, `actions/upload-artifact`, `actions/download-artifact`) con `persist-credentials: false`.
- Permisos mínimos (`contents: read` en validación; `packages: write` aislado al job `publish-ghcr` en `main`).
- Sin `pull_request_target`, sin PAT, sin secretos de Kubernetes ni tokens de Argo CD.
- Imagen compatible con Kubernetes y GitOps (`runAsNonRoot`, puerto `8080`, sondas `/health/live` y `/health/ready`, despliegue por digest `@sha256:...`).

## Diferenciación de estado (BI-01)

| Elemento | Estado actual | Observaciones |
|---|---|---|
| Base técnica, `.editorconfig`, `.gitattributes`, `.gitignore`, `.dockerignore`, `Dockerfile` y `.github/workflows/ci.yml` | **Implementado localmente** | Validado en máquina local; sin commit ni push en este encargo. |
| CI remoto en PR hacia `develop` (`Build and test (.NET 10)`, `Docker build verification`) | **No ejecutado todavía** | Se ejecutará en GitHub Actions tras autorizar commit, push y apertura de PR. |
| Publicación en GHCR (`Publish image to GHCR`) | **Configurada, no ejecutada todavía** | Se ejecuta exclusivamente tras `push` a `main` cuando ambos jobs previos aprueban. |
| Rulesets / protección de ramas (`develop` y `main`) | **No configurado en BI-01** | Se configurará cuando se autorice, enlazando únicamente los checks reales del workflow. |
| Despliegue declarativo en `saas-infra` / Argo CD / K3s | **Fuera de alcance en BI-01** | Se gestionará mediante PR en `saas-infra` con el digest inmutable tras publicación. |
