# Prompt para la primera sesión de Claude Code (CustodyChain)

Copia la carpeta en `~/Escritorio/Proyectos_Portfolio_NET10/CustodyChain`, entra en ella, ejecuta `git init` y `claude`, y pega esto:

---

Lee AGENTS.md y SHARED-LESSONS.md completos antes de empezar. Vamos a construir CustodyChain por fases, una por sesión, y hoy solo la **fase 1** (sección 9).

Antes de escribir código:
1. Resume en 5 líneas qué vas a crear en esta fase.
2. Comprueba con `dotnet --list-sdks`, `docker --version` y `dapr --version` qué tengo instalado (no uses Dapr en este proyecto salvo que lo justifiques).
3. Busca en NuGet las versiones estables actuales de los paquetes que vayas a usar y ponlas en Directory.Packages.props.

Al terminar la fase:
- `dotnet build` con 0 avisos y `dotnet test` en verde.
- Actualiza README.md, docs/roadmap.md y la sección "Current status" de AGENTS.md.
- Propón el mensaje de commit (en inglés) y dime cómo probarlo a mano.

Pregúntame antes de cambiar cualquier decisión de AGENTS.md.
