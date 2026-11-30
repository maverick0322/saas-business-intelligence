# CLAUDE.md — Business Intelligence

@AGENTS.md

`AGENTS.md` es la fuente canónica de reglas de BI. La importación evita duplicar reglas y decisiones. Leer el encargo explícito, los contratos reales y las instrucciones de subdirectorios aplicables antes de trabajar.

En Claude Code:
- Confirmar que el repositorio y la rama existen, inspeccionar estado/diff y preservar cambios ajenos. Si el repositorio aún no existe, no crearlo ni inicializarlo sin autorización.
- Distinguir análisis/diseño de implementación. No adoptar automáticamente la propuesta stateless/Vertical Slices, no inventar APIs proveedoras y no ampliar los ocho KPI.
- Presentar un plan breve para tareas de varias partes; respetar el alcance aprobado y no delegar acciones que el usuario no autorizó.
- No evadir sandbox, restricciones de red o permisos de comandos. Nunca imprimir secretos ni payloads clínicos en la conversación, terminal o reportes.
- Acreditar verificaciones según `AGENTS.md` y el estado real del repo; no afirmar CI, integración o publicación si no se ejecutaron. Entregar evidencia y condiciones pendientes.
- No hacer commit, push, PR, merge, promoción, publicación ni despliegue salvo autorización explícita del encargo para esa acción. No modificar repositorios de proveedores ni saas-infra.

Este archivo no autoriza implementar BI-00, BI-01 ni otros incrementos. Las decisiones de diseño y el encargo se ratifican por separado.
