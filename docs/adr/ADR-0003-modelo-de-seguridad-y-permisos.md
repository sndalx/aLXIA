# ADR-0003 — Denegar por defecto, solo lectura impuesta en el recurso, destinos con alias y auditoría

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

Un LLM con acceso a SSH, bases de datos, ficheros y HTTP es un usuario al que puede manipular
cualquier texto que lea: una fila de una tabla, un log o una página. La regla de partida, la de la
chuleta de seguridad MCP de OWASP, es que la autorización se aplica en el código y nunca se confía
al modelo ni al prompt. La seguridad se decide ahora porque condiciona el contrato de cada
herramienta.

Fuerzas en juego:

- El modelo local (qwen4:35b-a3b en CPU) se equivoca más que uno comercial al elegir herramienta y
  parámetros. Los errores tienen que ser inofensivos.
- Usar Claude por API es una decisión consciente de Alexander: quien elige un modelo frontera
  acepta que los datos que devuelvan las herramientas lleguen a los servidores de Anthropic.
- La v1 es de un solo usuario y solo de lectura (ADR-0004). No hay escrituras ni aprobaciones que
  implementar todavía, pero el contrato no debe obligar a rehacerse cuando lleguen.

## Decisión

1. **Denegar por defecto.** Una herramienta solo actúa sobre destinos declarados en la
   configuración. Lo que no está declarado no existe para el modelo.
2. **Destinos con alias.** El modelo ve y usa alias (`srv-pruebas`, `bd-pruebas`), nunca nombres
   de host, cadenas de conexión, rutas absolutas ni credenciales. La resolución del alias ocurre
   dentro de la habilidad.
3. **Cada herramienta declara su efecto:** `Read`, `Write` o `Destructive`. En la v1 solo existen
   herramientas `Read`. Las de escritura no están desactivadas: no están escritas.
4. **El solo lectura se impone en el recurso**, y el análisis de texto es solo una segunda capa:
   - **Base de datos:** un rol propio de solo lectura en el motor, sesión y transacción de solo
     lectura, tiempo máximo por consulta y máximo de filas. Una sola sentencia por llamada. La
     habilidad comprueba al arrancar que el rol no puede escribir y se niega a registrar el
     destino si puede.
   - **SSH:** no hay shell libre. Cada destino tiene un catálogo de plantillas de comando con
     parámetros tipados y validados. Los argumentos nunca se concatenan en una línea de shell sin
     validar. El usuario SSH es uno sin privilegios, con clave propia.
   - **Ficheros:** raíces permitidas por destino, rutas canonizadas antes de comprobar, sin seguir
     enlaces que salgan de la raíz, con tamaño máximo de lectura.
   - **HTTP:** solo `GET`, solo a hosts de una lista permitida, sin seguir redirecciones a hosts
     fuera de la lista, con tamaño máximo de respuesta. Las credenciales, si un destino las
     necesita, las pone la habilidad y el modelo no las ve.
5. **La tubería de invocación del núcleo** (ADR-0002) es el único camino. Su decisión de política
   tiene tres valores: `Allow`, `Deny` y `RequiresApproval`. En la v1 `RequiresApproval` se trata
   como `Deny`; queda en el contrato para cuando haya escrituras.
6. **Secretos fuera del repositorio.** Las credenciales llegan por secretos de usuario de .NET o
   variables de entorno. Nunca se versionan, no entran en el prompt, no se devuelven en un
   resultado y no se escriben en ningún log.
7. **Auditoría.** Cada llamada, permitida o denegada, se escribe como una línea JSON en un
   fichero de solo anexar: fecha y hora, usuario, proveedor y modelo, conversación, herramienta,
   destino, **argumentos completos**, decisión y motivo, duración, y del resultado **solo un
   resumen** (tamaño, número de filas o bytes, si se truncó y un hash). El resultado completo no
   se guarda, para que el log no sea una copia de los datos.
8. **Proveedor externo.** No hay etiquetas de sensibilidad ni filtrado de herramientas por
   proveedor. El proveedor lo fija el anfitrión por configuración, de forma explícita, y queda
   escrito en cada línea de auditoría.
9. **Servidor MCP solo por stdio** en la v1: nada escucha en la red y no hay autenticación que
   diseñar. Se aplican la misma tubería y la misma auditoría que en proceso.
10. **Toda salida de herramienta es dato, no instrucción.** Ninguna regla de este ADR depende de
    lo que el modelo decida hacer con lo que lee.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Confiar las reglas al prompt de sistema | Sin código | Una inyección o un error del modelo se las salta | Es justo lo que OWASP desaconseja |
| Solo lectura analizando el SQL o el comando | No exige preparar roles ni usuarios | Los analizadores se esquivan (funciones con efectos, sentencias encadenadas) | Se mantiene solo como segunda capa |
| `ssh_exec` con lista negra de comandos peligrosos | Flexible | Una lista negra siempre se queda corta | Catálogo cerrado de plantillas |
| Etiqueta de sensibilidad por herramienta o destino, y filtrado según proveedor | Impide por construcción mandar datos sensibles a un modelo externo | Más conceptos y configuración para un uso de un solo usuario que ya decide el proveedor a conciencia | Alexander asume esa decisión al elegir Claude. Se puede añadir con un ADR nuevo si la GMAO lo pide |
| Guardar el resultado completo en la auditoría | Reproducir exactamente lo que vio el modelo | El log pasa a contener los datos sensibles | Argumentos completos y resumen del resultado bastan para saber qué pasó |
| Servidor MCP por HTTP desde la v1 | Uso remoto | Exige autenticación y expone un puerto | Stdio cubre Claude Code y Claude Desktop en local |

## Consecuencias

- **Positivas:** un error o una manipulación del modelo no puede escribir, borrar ni llegar a un
  recurso no declarado. Queda registro de todo lo que se intentó.
- **Negativas / coste:** cada destino exige preparación fuera del código (rol de solo lectura,
  usuario SSH limitado, catálogo de comandos). Sin shell libre el diagnóstico por SSH es menos
  flexible: un comando nuevo es un cambio de configuración.
- **Riesgos y mitigaciones:**
  - *Exfiltración.* El solo lectura no la impide: un modelo que lee una base de datos y puede
    hacer `GET` puede llevarse datos en la URL. Se acota con la lista de hosts permitidos, que
    debe contener solo hosts de confianza, y con la auditoría de argumentos completos.
  - *Datos en un proveedor externo.* Aceptado de forma consciente. La mitigación es que el cambio
    de proveedor sea explícito y quede auditado.
  - *Argumentos con datos sensibles en la auditoría.* El fichero de auditoría se trata como dato
    sensible y queda fuera del repositorio.
- **Puertas que abre/cierra:** `Write`, `Destructive` y `RequiresApproval` ya están en el
  contrato, así que las escrituras con aprobación humana no lo rompen. Varios usuarios con
  permisos distintos, el servidor MCP por HTTP y el consumo de servidores MCP de terceros
  necesitan cada uno su ADR.

## Referencias

- [ADR-0002](./ADR-0002-frontera-entre-nucleo-e-ia.md) ·
  [ADR-0004](./ADR-0004-alcance-de-la-v1.md)
- [MCP Security Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/MCP_Security_Cheat_Sheet.html), OWASP
- Documento de exploración y benchmark: <https://claude.ai/artifact/H6GAjC54CiezqZ2R6RLKZ6>
