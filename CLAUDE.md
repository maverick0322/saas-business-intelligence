# CLAUDE.md — Business Intelligence

@AGENTS.md

`AGENTS.md` es la fuente canónica de reglas permanentes de `maverick0322/saas-business-intelligence`. La importación evita duplicar reglas y decisiones. Leer el encargo explícito, los contratos reales y la documentación aplicable del incremento antes de trabajar.

En Claude Code:
- Confirmar rama, `HEAD`, estado/diff y preservar cambios ajenos sin sobrescribirlos.
- Distinguir análisis/diseño de implementación aprobada; respetar el alcance del incremento autorizado y los ocho KPI congelados de CU-16.
- Presentar un plan breve para tareas de varias partes y no delegar acciones que el usuario no autorizó.
- No evadir sandbox, restricciones de red o permisos de comandos. Nunca imprimir secretos, JWT ni payloads clínicos en la conversación, terminal o reportes.
- Acreditar verificaciones según `AGENTS.md` y el estado real del repositorio; no afirmar CI remoto, integración viva o publicación si no se ejecutaron. Entregar evidencia y condiciones pendientes.
- No hacer commit, push, PR, merge, promoción, publicación ni despliegue salvo autorización explícita del encargo para esa acción. No modificar repositorios de proveedores ni `saas-infra`.

Este archivo no es un encargo ejecutable ni autoriza incrementos por sí mismo.
