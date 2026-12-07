# ADR-0004 — Alcance de la v1 y lo que no se reimplementa

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

La idea inicial reunía cinco habilidades (SSH, base de datos, HTTP/REST, web y ficheros), dos
adaptadores, el consumo de servidores MCP externos y la integración en la GMAO. Es demasiado para
una primera versión hecha por una persona, y buena parte ya existe en el ecosistema .NET. La v1
tiene que responder a una pregunta concreta: **si un modelo local en CPU es útil con estas
herramientas, y cuánto peor es que Claude**, con números y no por impresión.

Fuerzas en juego:

- El equipo de desarrollo (ALX265K) no tiene Docker ni WSL ni bases de datos locales. Sí hay un
  servidor VPS para pruebas.
- La medición previa del 2026-12-07 deja a `qwen4:35b-a3b` como primer modelo local.
- La integración en la GMAO está lejos y queda aparcada.

## Decisión

**Dentro de la v1:**

1. El núcleo `aLX.IACore`: catálogo, tubería de invocación, política y auditoría (ADR-0002 y
   ADR-0003).
2. Cuatro habilidades de solo lectura:
   - `aLX.IACore.Database`: consultas sobre **PostgreSQL** con Npgsql. Otros motores, después.
   - `aLX.IACore.Ssh`: comandos de un catálogo cerrado, con SSH.NET.
   - `aLX.IACore.Files`: listar, leer y buscar dentro de raíces permitidas.
   - `aLX.IACore.Http`: `GET` mínimo a hosts permitidos.
3. `aLX.IACore.Mcp`: servidor MCP por stdio que publica el mismo catálogo. Es opcional en la
   arquitectura, pero entra en la v1 porque es fino y porque un segundo consumidor es lo que
   demuestra que la frontera del ADR-0002 está bien puesta. Se prueba desde Claude Code.
4. `aLX.IACore.Console`: anfitrión de prueba que cambia por configuración entre Ollama
   (`qwen4:35b-a3b` primero) y Claude por API.
5. Un **juego de 15 a 20 tareas** con resultado esperado, ejecutable contra cualquier modelo, que
   da el porcentaje de tareas resueltas y el tiempo por tarea. Incluye la comparación de
   descripciones en español e inglés (ADR-0001).
6. Pruebas unitarias de la política sin recursos externos, y pruebas de integración de SSH y
   PostgreSQL **contra el VPS de pruebas**, con usuarios limitados. Los datos de conexión llegan
   por variables de entorno y, si faltan, esas pruebas se omiten con un aviso.

**Fuera de la v1:**

- Búsqueda web y lectura de páginas arbitrarias.
- Consumir servidores MCP de terceros. No hay nada que construir: es un `McpClient` en el
  anfitrión. Lo que falta es decidir cómo se confía en ellos, y eso pide su ADR.
- Escrituras en cualquier habilidad y aprobaciones humanas.
- Servidor MCP por HTTP y autenticación.
- Microsoft Agent Framework, multiagente, RAG y memoria de conversación.
- Otros motores de base de datos, RunPod y cualquier interfaz gráfica.
- Integración en la GMAO y publicación de paquetes NuGet. En la v1 los proyectos se referencian
  entre sí dentro de la solución.

**No se reimplementa:**

| Necesidad | Se usa |
|-----------|--------|
| Abstracción de modelos y de herramientas | Microsoft.Extensions.AI (`IChatClient`, `AIFunction`) |
| Bucle de llamadas a herramientas | `FunctionInvokingChatClient` |
| Esquema JSON de los parámetros | `AIFunctionFactory` |
| Protocolo MCP | SDK C# oficial `ModelContextProtocol` |
| Cliente de Ollama | OllamaSharp |
| Cliente de Claude | paquete oficial `Anthropic` |
| SSH | SSH.NET |
| Acceso a PostgreSQL | Npgsql sobre ADO.NET, sin ORM |
| HTTP | `HttpClient` con `IHttpClientFactory` |
| Configuración, inyección de dependencias y logging | Microsoft.Extensions.* |

Lo que sí es trabajo propio: las habilidades como capa fina de política sobre esas bibliotecas, la
tubería de autorización y auditoría, y el juego de tareas.

**Criterio de éxito:** saber qué porcentaje del juego de tareas resuelve cada modelo y en cuánto
tiempo, con todas las llamadas auditadas y ninguna capaz de escribir.

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Las cinco habilidades desde el principio | Catálogo completo | La búsqueda web obliga a elegir proveedor y clave, y no es lo que diferencia al proyecto | Se deja fuera por decisión de Alexander |
| Dejar el adaptador MCP para después | Menos trabajo en la v1 | La frontera solo se prueba con un consumidor | Es poco código y valida el diseño |
| Empezar con SQLite como base de pruebas | No necesita servidor | No ejercita roles ni transacciones de solo lectura, que son el control real | PostgreSQL es el motor de destino y hay un VPS |
| Construir un bucle de agente propio | Control total | Reimplementa `FunctionInvokingChatClient` | Regla de este ADR |
| Publicar paquetes NuGet desde la v1 | Listo para consumir | Versionado y publicación sin ningún consumidor | La GMAO está aparcada |

## Consecuencias

- **Positivas:** una v1 pequeña que responde a la pregunta de fondo y ejercita los dos caminos de
  consumo. Poco código propio que mantener.
- **Negativas / coste:** sin búsqueda web ni escrituras la v1 sirve para diagnosticar y consultar,
  no para actuar. Las pruebas de integración dependen de un VPS externo al equipo.
- **Riesgos y mitigaciones:** que el alcance crezca por el camino. Lo que no está en la lista
  "dentro" necesita un ADR nuevo. Las versiones de las bibliotecas se fijan y se comprueban al
  empezar la etapa 1, porque este ecosistema cambia rápido.
- **Puertas que abre/cierra:** el resultado del juego de tareas decide la siguiente etapa: seguir
  en CPU local, probar un modelo mayor en RunPod, o apoyarse más en Claude.

## Referencias

- [ADR-0001](./ADR-0001-nombre-y-namespaces.md) ·
  [ADR-0002](./ADR-0002-frontera-entre-nucleo-e-ia.md) ·
  [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md)
- Documento de exploración y benchmark: <https://claude.ai/artifact/H6GAjC54CiezqZ2R6RLKZ6>
