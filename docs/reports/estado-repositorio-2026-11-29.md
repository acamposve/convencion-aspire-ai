# Estado del repositorio y siguiente tarea

**Fecha de lectura:** 2026-11-29 · **Repositorio:** `acamposve/convencion-aspire-ai` (local: `C:\proyectos\convenciones`)
**Rama de trabajo:** `fix/implicit-flow-auth-links` (ya fusionada) · **`main` en GitHub:** `aab93bc` (PR #160)
**Alcance:** lectura de código, documentación, historial Git, issues/PRs y ejecuciones de CI. **No se ejecutó ninguna suite de pruebas ni despliegue para este informe.**

> Cada afirmación va marcada: **[observado]** = lo verifiqué en el repositorio, Git, GitHub o los logs de CI;
> **[diseño]** = decisión registrada en la documentación; **[suposición]** = inferencia mía sin comprobación directa.

---

## 1. Resultado en una línea

El MVP está completo, probado y desplegado en staging con CI verde; lo que queda no es construir features
sino **cerrar evidencia y decisiones**: 10 trabajos pendientes (2 bugs «high» que dicen estar arreglados pero
siguen abiertos, 1 test intermitente, 2 peticiones del cliente, T17, y 2 issues bloqueados por decisiones) y
**9 decisiones del Product Owner**. El siguiente paso con más valor y menos coste es **verificar en staging el
arreglo de teardown (#158) y cerrar #133/#145, completando T19 AC5 (#132)**.

---

## 2. Trabajo ya realizado

### 2.1 Alcance entregado

| Área | Estado | Evidencia |
|---|---|---|
| T1–T16, T18 (fundación de seguridad, flujo documental, dominio, CI, borrado del legado, staging) | **implementado** | `docs/tasks/README.md` [observado]; 259 commits; PRs fusionados hasta #160 |
| T19 Operaciones (runbook, restore drill, smoke gate, monitoring) | **en curso, 3 de 4 entregables escritos** | `docs/tasks/task-19-production-readiness.md` L3-6, L44-53 [observado] |
| T17 Aspire | **abierto** | los recursos .NET del AppHost no arrancan (`README.md` L109-112) [observado] |
| Remediación auditoría production-v1 (P1-001…P2-005, A-02) | **13 de 15 registros cerrados**; 6 puntos abiertos que dependen de decisión | `docs/tasks/README.md` L79-95 [observado] |
| Producción | **no aprobada**, sin entorno ni datos reales | `README.md` L22-24 [observado] |

### 2.2 Hecho verificado en las últimas 48 h

- **[observado]** 15 PRs fusionados, todos el 2026-11-28 (#143 → #160): guía de primeros pasos, aviso del worker
  en cola, ADR-030 (invitaciones), renombrado al vocabulario del cliente, comparación estilo sistema original
  (#138a/b: materia, resumen, validez, directorio de publicados, filtros por sector/tipo/estado), catálogos en el
  seed, migración a SDK .NET 11, alta de usuarios por invitación de punta a punta (#146a/b) y dos correcciones de
  autenticación (#159 endpoint de invitación, #160 flujo implícito para enlaces de correo en cualquier pestaña).
- **[observado]** CI en `main` verde sobre `1e019f4` (run [46169065648](https://github.com/acamposve/convencion-aspire-ai/actions/runs/46169065648)):
  5 jobs en verde — build Release con warnings como errores + **253 pruebas unitarias + 389 de integración + 10 de
  arquitectura**, migraciones sobre PostgreSQL 17, typecheck/tests/build web con escaneo del bundle, escaneo de
  secretos y guarda del worker.
- **[observado]** Staging vivo: el *ops probe* programado pasó hoy 2026-11-29 09:29 UTC (run 46247640110).
- **[observado]** Último despliegue: 2026-11-28 15:49 UTC (run 46161923302, verde) sobre `ad4865b` (#159).
- **[observado]** Artefactos producidos y **sin commitear** en la raíz: `demo-sistema.pptx` / `.pdf` (13 diapositivas:
  demo de los 6 pasos + bitácora de la primera sesión con el cliente) y `funcionamiento-del-sistema.docx` / `.pdf`
  (documento de referencia funcional y técnica, v1.0), más `docs/project-assessment.md` (evaluación externa del 2026-11-21).

---

## 3. Siguiente tarea recomendada

**T19 — slice D: verificar el arreglo de teardown en staging, cerrar #133/#145 y completar AC5 (#132).**

**Por qué esta y no otra:**

1. **[observado]** #133 y #145 son los dos únicos issues con prioridad **high** que siguen abiertos. El PR #158 dice
   arreglarlos y está fusionado y desplegado — pero **el gate de staging no se ejecuta desde el 2026-11-28 10:21**,
   antes de #158 (15:27) y de los dos despliegues posteriores: el arreglo **no se ha ejercitado nunca**.
2. **[observado]** #133 bloquea la repetición de #47 (`provision` se niega a correr con restos del ejercicio anterior).
   Cerrar #133 desbloquea la evidencia viva que pide el sign-off #5.
3. **[diseño]** T19 AC5 exige comprobar con salida real que ningún log filtra secretos (issue #132); es el único
   criterio de aceptación de T19 puramente pendiente y no depende de ninguna decisión.
4. No introduce arquitectura nueva ni toca contratos: es verificación y, si falla, corrección localizada.

**Pasos concretos**

| # | Paso | Resultado esperado |
|---|---|---|
| 1 | Despachar `Staging smoke` (workflow 403664738) contra el staging actual y leer el `step summary` | Gate verde; el teardown no deja acuerdo publicado, ni tenant, ni run |
| 2 | Repetir los 3 caminos de residuo que enumera #145 (fallo de login en teardown, job que lo invoca, restos del ejercicio) | 0 residuos; o nueva evidencia para reabrir el diagnóstico |
| 3 | Comprobar el borrado de usuario con filas en `platform.audit_entry` (trigger append-only de #133) | El tenant de staging queda limpio y `provision` vuelve a correr |
| 4 | Capturar logs reales de `api`, `worker` y migrador en una ventana normal y buscar JWT/`service_role`/cadenas de conexión | AC5 cumplido con evidencia → cerrar #132 |
| 5 | Actualizar `docs/tasks/task-19-production-readiness.md` (tabla de criterios) y `docs/tasks/README.md` | Índice coherente con la realidad |

**Requisito previo:** el *stage* `flows` del gate crea y borra datos sintéticos en un tenant dedicado. El sign-off #9
(autorización permanente del gate) sigue abierto: **hay que confirmar la autorización antes de despacharlo**; ya se
ejecutó en verde dos veces (2026-11-07 y 2026-11-22), así que el precedente existe, pero la autorización de uso
continuado no está registrada.

**Alternativa si se prefiere atacar el riesgo de CI primero:** #149 (test intermitente
`ClaimDeleteRaceTests`). Es prioridad *medium*, pero un test intermitente en la puerta de release falla en el peor
momento. No lo recomiendo como siguiente porque no desbloquea nada más.

---

## 4. Cuántas tareas pendientes

**Total: 19 pendientes** — 10 de trabajo técnico + 9 decisiones que no puede resolver el código.

### 4.1 Trabajo técnico (10)

| # | Prioridad | Item | Estado real |
|---|---|---|---|
| #133 | high | staging: teardown incompatible con auditoría append-only y restos sin limpiar | PR #158 desplegado, **sin verificar**; issue abierto |
| #145 | medium | `smoke.sh`: tres caminos de residuo en el teardown | PR #158 desplegado, **sin verificar**; issue abierto |
| #137 | high | Guía de primeros pasos (4 pasos + capturas reales) | Documento escrito (`docs/operations/guia-primeros-pasos.md`), **falta validación de punta a punta y uso por el cliente** |
| #136 | medium | Ayuda contextual (tooltips accesibles) en cada ítem del menú | No iniciado |
| #149 | medium | Test intermitente en CI: `ClaimDeleteRaceTests` deja un attempt activo | No iniciado |
| #132 | medium | T19 AC5 — verificar con logs reales que no se filtran secretos | No iniciado |
| #89 | medium | P14 — endurecer la inspección read-only de staging y su cadena de confianza | No iniciado (verificado como inexistente el 2026-11-22) |
| #47 | high | P9 — revisión de seguridad y aceptación de la IA | Mayormente probado; **faltan evidencia viva, drill de kill-switch y términos del proveedor** |
| #52 | medium | A5 — piloto y preparación para producción | **No iniciado; bloqueado por corpus anotado y decisiones** |
| T17 | — | Investigación Aspire: los recursos del AppHost no arrancan | Abierto |

### 4.2 Decisiones pendientes del Product Owner (9)

`docs/operations/owner-signoffs.md` — ninguna se resuelve escribiendo código:

1. Ratificar o cambiar el enunciado de capacidad (P2-005).
2. Puerta de calidad IA y términos del proveedor (P1-006 fase 2).
3. Política de copias de seguridad: frecuencia, retención, PITR y RTO a ensayar (P1-007).
4. Umbrales de SLO y quién recibe la alerta (P1-009).
5. Autorizar el drill de staging a dos tenants y el drill de kill-switch (#47).
6. Política de presupuesto de IA: quién crea filas, límite mensual, regla de sobregasto (P1-005).
7. Alcance de `company.read_all` — hallazgo F-08-1 (P1-008).
8. Calendario de rotación de credenciales.
9. Autorización permanente del smoke gate como condición de release.

**Relación con otras cifras:** los 6 puntos abiertos de la tabla de remediación de `docs/tasks/README.md`
(P1-005 política, P1-006 fase 2, P1-007 política, P1-008 F-08-1, P1-009 SLO, P2-005 enunciado) **son** las
decisiones 1–4, 6 y 7; no se suman aparte. De los criterios de aceptación de T19, 3 están cumplidos, 1 cumplido
solo en local, 1 parcial y 1 pendiente — se resuelven dentro de los items #132, #133 y la decisión 8.

---

## 5. Desviaciones y riesgos detectados en esta lectura

| # | Hallazgo | Evidencia | Impacto |
|---|---|---|---|
| D-1 | **`README.md` miente sobre el SDK.** Dice «.NET SDK 10 · `global.json` fija `10.0.401`» | `README.md` L100-103 vs `global.json` `11.0.100` y CI `dotnet-version: 11.0.x` | Un recién llegado instala el SDK equivocado y no compila |
| D-2 | **El índice de tareas está congelado en 2026-11-22.** 15 PRs posteriores sin reflejar; T19 figura como `planned` aunque tiene 3 slices hechos | `docs/tasks/README.md` L6-10, L69-71 vs `task-19` L3-6 | El estado del proyecto se lee mal; se planifica sobre datos viejos |
| D-3 | **`main` local y su referencia remota están obsoletos** (`ad4865b`): GitHub está en `aab93bc`. La rama actual ya se fusionó (#160) | `git log main` vs `gh api .../commits/main` | Riesgo de ramificar desde un punto viejo; rama muerta que conviene podar |
| D-4 | **Staging no tiene #160**, el arreglo que hace funcionar los enlaces de correo en cualquier pestaña | Deploy 15:49 < merge de #160 a las 16:02 | La corrección de autenticación no está operativa donde el cliente prueba |
| D-5 | **El smoke gate no se ejecuta desde 10:21** y ya llevó dos despliegues por delante | runs 46134775926 vs deploys 15:20 / 15:49 | El despliegue que arregla el teardown nunca se ha probado corriendo |
| D-6 | **Cuatro entregables del cliente sin commitear** (demo y documento funcional en pptx/pdf/docx) | `git status` | Se pueden perder; no están en el historial ni en el respaldo |
| D-7 | **`docs/project-assessment.md` sin commitear** y con dos afirmaciones ya superadas (dice que el README niega el despliegue y que no hay tests de arquitectura) | `docs/project-assessment.md` L32, L34 vs A-02 implementado y `README.md` L20-21 | Documento de evaluación desactualizado circulando |
| D-8 | **Los criterios de T19 se declaran cumplidos «cuando corra»** (el ops probe «no ha corrido contra staging todavía») | `task-19` L51 | Estado declarado por diseño, no por ejecución |

---

## 6. Acciones triviales que se pueden hacer de inmediato

1. Desplegar `main` en staging (dispatch de `Deploy staging`) para que #160 esté operativo y luego ejecutar el gate.
2. Sincronizar `main` local (`git fetch`) y podar la rama fusionada.
3. Corregir `README.md` L100-103 (SDK 11, runtime 10) y actualizar `docs/tasks/README.md` + `task-19`.
4. Decidir si los 4 artefactos del cliente y el informe de evaluación se commitean, se archivan o se descartan.

---

## 7. Ejecución del plan (2026-11-29, 10:36–10:45 UTC)

**[observado — ejecutado en esta sesión.]**

| Paso | Comando / workflow | Resultado |
|---|---|---|
| Despliegue | `Deploy staging`, run [46253191424](https://github.com/acamposve/convencion-aspire-ai/actions/runs/46253191424) | **verde**, `main` `aab93bc`, 2 m 15 s (10:36:55→10:39:10 UTC). Incluye la guarda `Worker__Enabled=false` sobre la configuración renderizada y la comprobación de readiness por la dirección pública |
| Gate de release | `Staging smoke`, `mode=flows`, run [46253394022](https://github.com/acamposve/convencion-aspire-ai/actions/runs/46253394022) | **verde**, 2 jobs: `Release smoke gate` (40 s) y `Clean up after the gate` (19 s); el job de solo lectura quedó omitido, como corresponde a `flows` |
| Filas residuales | consulta independiente a PostgreSQL de staging (14 tablas del bloque de teardown) | `left_rows=0 tables_with_rows=0` |
| Identidad conservada | misma consulta | `company=1 account=1 role_grant=1` — el tenant, su cuenta y su concesión de rol se mantienen para reutilización (la auditoría es append-only, #133) |
| Objetos de Storage | listado del bucket con la clave de servicio (sin imprimirla) | 0 objetos bajo el prefijo `0554968743eb441389432a64533d9445` del tenant de humo; el bucket raíz tiene 3 prefijos de otras empresas |
| Portal público | `GET /api/public/agreements` sin token | `{"items":[],"page":1,"pageSize":25,"total":0}`, sin ninguna coincidencia de `SMOKE` |
| AC5 (#132) | `docker compose logs api worker caddy` (1.284 líneas) + valores exactos de 4 secretos leídos del entorno del contenedor (comparados sin imprimirlos) | 0 coincidencias para 8 patrones y 0 para cada valor de secreto, incluida la contraseña de base de datos decodificada |
| AC5 en despliegue y gate | logs de los dos workflows | 0 coincidencias; la única aparición de `Database__Password` es el texto del propio script (`printf 'Database__PasswordBase64=%s\n'`), no un valor; GitHub enmascaró 17 valores en el despliegue y 32 en el gate |

**Conteo exacto de objetos.** El gate sube un único PDF sintético por ejecución (`smoke.sh:220`) y el teardown
aborta si `deleted < expected`, así que la ejecución verde implica 1 de 1 objetos eliminados. El número exacto
lo escribe el gate en el *step summary*, que la API de GitHub no expone; la comprobación independiente del
bucket (0 objetos bajo el prefijo del tenant) es la evidencia utilizable.

**Lo que esto cambia respecto de §3 y §5.** D-4 (staging sin #160) y D-5 (gate sin ejecutar desde el día
anterior) quedan cerrados por esta ejecución. #133, #145 y #132 están listos para cerrar con esta evidencia;
ninguno de los tres depende de una decisión del Product Owner.