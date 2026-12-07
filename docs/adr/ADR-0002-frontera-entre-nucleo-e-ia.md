# ADR-0002 — El núcleo depende de las abstracciones de Microsoft.Extensions.AI, y de ningún proveedor ni protocolo

- **Estado:** Propuesto
- **Fecha:** 2026-12-07
- **Decisores:** Alexander

## Contexto

El punto de partida era "un núcleo de habilidades sin dependencia de IA", con un adaptador en
proceso a `AIFunction`/`IChatClient` y un adaptador MCP opcional. Hay que decidir qué significa
exactamente esa frontera, porque determina qué paquetes referencia cada proyecto y dónde vive la
política de seguridad.

Fuerzas en juego:

- El documento de exploración proponía anotar las habilidades con `[McpServerTool]`. Eso mete el
  SDK de MCP dentro de cada habilidad y hace obligatorio lo que queremos opcional.
- Una herramienta necesita, se haga como se haga, un nombre, una descripción, un esquema JSON de
  sus parámetros y una forma de invocarla. `AIFunction` y `AIFunctionFactory` de
  Microsoft.Extensions.AI (M.E.AI) ya dan todo eso a partir de un método .NET normal.
- El SDK C# de MCP se apoya en M.E.AI: un servidor MCP puede publicar una `AIFunction` y un
  cliente MCP devuelve herramientas que son `AIFunction`.
- La política y la auditoría (ADR-0003) tienen que aplicarse igual venga la llamada del anfitrión
  en proceso o del servidor MCP.
- Usar las habilidades desde la GMAO sin un LLM por medio queda aparcado: hoy no es un requisito.
- Criterio de Alexander: apoyarse en las abstracciones de Microsoft es un buen punto de partida.

## Decisión

"Sin dependencia de IA" se concreta así: **el núcleo no depende de ningún proveedor de modelos ni
de ningún protocolo, pero sí de `Microsoft.Extensions.AI.Abstractions`.**

1. **Las habilidades son clases .NET normales.** Sus métodos públicos llevan `[Description]` de
   `System.ComponentModel` y un atributo propio de `aLX.IACore` que declara el efecto de la
   herramienta (ADR-0003). El código de una habilidad no menciona modelos, prompts ni MCP.
2. **El núcleo `aLX.IACore` referencia `Microsoft.Extensions.AI.Abstractions`** y expone el
   catálogo como una colección de `AIFunction`. No se crea un descriptor de herramienta propio ni
   un paquete adaptador aparte para M.E.AI.
3. **Una única tubería de invocación** vive en el núcleo: autorizar, ejecutar, acotar el resultado
   y auditar. Cada herramienta del catálogo es una `AIFunction` que envuelve al método real y pasa
   por esa tubería. No existe forma de obtener del catálogo una herramienta sin envolver.
4. **El núcleo nunca ve un `IChatClient` ni lleva el bucle de llamadas.** Elegir el modelo y
   ejecutar el bucle (`FunctionInvokingChatClient`) es cosa del anfitrión.
5. **El anfitrión aporta un contexto de invocación** con el usuario, el proveedor y modelo en uso
   y un identificador de conversación. La tubería lo usa para decidir y para auditar.
6. **Los proveedores quedan fuera del núcleo.** `OllamaSharp` y el paquete `Anthropic` solo los
   referencian los anfitriones.
7. **MCP queda fuera del núcleo.** `aLX.IACore.Mcp` es el único proyecto que referencia el SDK
   `ModelContextProtocol`, y publica las mismas `AIFunction` del catálogo, ya envueltas.
8. **Resultados tipados y acotados.** Cada herramienta devuelve un tipo propio con límites
   explícitos (filas, bytes) y una marca de truncado. La serialización a JSON la hace M.E.AI.
9. **Las denegaciones y los fallos previstos vuelven al modelo como resultado estructurado**
   (código y mensaje), no como excepción, para que pueda corregir la llamada. Las excepciones
   quedan para los fallos no previstos, y también se auditan.

Dependencias resultantes:

```
aLX.IACore            -> Microsoft.Extensions.AI.Abstractions
aLX.IACore.<Skill>    -> aLX.IACore + su biblioteca (Npgsql, SSH.NET)
aLX.IACore.Mcp        -> aLX.IACore + ModelContextProtocol
anfitriones           -> aLX.IACore(.*) + OllamaSharp / Anthropic + Microsoft.Extensions.AI
```

## Alternativas consideradas

| Alternativa | Pros | Contras | Por qué no |
|-------------|------|---------|-----------|
| Núcleo estricto: cero paquetes de IA, descriptor propio de herramienta y un adaptador `aLX.IACore.ExtensionsAI` | El núcleo sirve tal cual a código sin LLM; aislado del ritmo de versiones de M.E.AI | Un proyecto más y un descriptor que duplica lo que ya es `AIFunction`; hay que mantener la traducción | El uso sin LLM está aparcado y la dependencia evitada es pequeña y estable. Si ese uso llega, se extrae con un ADR nuevo |
| Anotar las habilidades con `[McpServerTool]` | Lo mínimo para publicar por MCP | MCP pasa a ser obligatorio; la política queda fuera del camino en proceso | Contradice el adaptador MCP opcional |
| Solo MCP: todo consumidor pasa por un servidor | Una sola vía; aislamiento de proceso | Un salto de proceso siempre, y más piezas que desplegar | La consola y la futura GMAO quieren uso en proceso |
| Construir sobre Microsoft Agent Framework | Agentes, aprobaciones y flujos ya hechos | Mucho más de lo que la v1 necesita; ata las habilidades a un marco de agentes | Se puede añadir encima más tarde, porque consume `AIFunction` |

## Consecuencias

- **Positivas:** menos código propio; las habilidades se pueden probar como clases normales; la
  política se escribe una vez y vale para los dos caminos; cambiar de modelo es configuración del
  anfitrión.
- **Negativas / coste:** todos los proyectos de habilidades arrastran
  `Microsoft.Extensions.AI.Abstractions`, y el núcleo sigue su calendario de versiones.
- **Riesgos y mitigaciones:** un cambio incompatible en M.E.AI afectaría al catálogo. Se acota
  porque solo el núcleo toca `AIFunction`: las habilidades no lo ven. La forma exacta de publicar
  una `AIFunction` ya envuelta desde el SDK de MCP se confirma con una prueba al empezar la
  etapa 1, antes de construir sobre ella.
- **Puertas que abre/cierra:** abre el uso directo desde Agent Framework y desde cualquier
  `IChatClient`. Deja para más adelante, con ADR propio, el uso de las habilidades sin LLM.

## Referencias

- [ADR-0001](./ADR-0001-nombre-y-namespaces.md) ·
  [ADR-0003](./ADR-0003-modelo-de-seguridad-y-permisos.md)
- [IChatClient](https://learn.microsoft.com/dotnet/ai/ichatclient) y
  [llamadas a herramientas en M.E.AI](https://learn.microsoft.com/dotnet/ai/conceptual/calling-tools)
- [SDK C# de MCP v1.0](https://devblogs.microsoft.com/dotnet/release-v10-of-the-official-mcp-csharp-sdk/)
- Documento de exploración y benchmark: <https://claude.ai/artifact/H6GAjC54CiezqZ2R6RLKZ6>
