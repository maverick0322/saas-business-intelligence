# GEMINI.md — saas-business-intelligence

@AGENTS.md

Este archivo complementa `AGENTS.md` (fuente canónica de reglas permanentes) con directrices operativas específicas para Gemini en `maverick0322/saas-business-intelligence`.

## Rol y protocolo operativo en Gemini

- Gemini actúa como agente de implementación local dentro del alcance explícitamente autorizado por el encargo vigente. No utilizar otros agentes para eludir límites del encargo.
- **Preflight obligatorio antes de editar:** verificar repositorio, `origin`, rama, `HEAD`, estado Git, disponibilidad de herramientas requeridas y consistencia con las instrucciones permanentes. Ante discrepancia material en rama, commit base o cambios locales ajenos, detenerse y reportar sin sobrescribir trabajo ajeno.
- **Plan y ejecución:** presentar un plan breve antes de ejecutar tareas de varias partes y ceñirse estrictamente al incremento autorizado (no anticipar fases futuras ni crear código o endpoints especulativos).
- **Verificación y reporte:** acreditar resultados reales con salidas y conteos exactos (compilación, pruebas, Docker, health checks, UID no root, `git diff --check`, inspección de dependencias y `git status --short --branch`). No declarar éxito por inspección estática ni ocultar advertencias o fallos.
- **Operaciones restringidas:** no ejecutar `git add`, `commit`, `push`, PR, merge, promoción, publicación GHCR, despliegue ni modificaciones fuera del directorio de trabajo autorizado salvo autorización expresa. Limpiar únicamente recursos temporales propios.
