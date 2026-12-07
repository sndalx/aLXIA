# aLXIA

Núcleo .NET 10 de habilidades (base de datos, SSH, ficheros, HTTP) que un LLM usa como
herramientas, con Ollama en local o con Claude por API. Toda llamada pasa por una única tubería
que autoriza, ejecuta, acota el resultado y audita.

Las decisiones de diseño están en [docs/adr](docs/adr/README.md).

## Estado

| Proyecto | Qué es | Estado |
|----------|--------|--------|
| `src/aLX.IA` | Catálogo de herramientas, tubería de invocación, política y auditoría | Hecho |
| `src/aLX.IA.Mcp` | Publica el catálogo como herramientas MCP | Hecho el adaptador; falta el servidor stdio |
| `aLX.IA.Database`, `.Ssh`, `.Files`, `.Http` | Las cuatro habilidades de la v1 | Pendiente |
| `samples/aLX.IA.Console` | Anfitrión de prueba con Ollama y Claude | Pendiente |

## Cómo se escribe una habilidad

Una habilidad es una clase normal. Cada herramienta es un método público con `[Tool]` y
`[Description]`; no menciona modelos ni MCP.

```csharp
public sealed class DiskSkill
{
    [Tool("ssh_disk_free", ToolEffect.Read)]
    [Description("Espacio libre en disco de un servidor.")]
    public DiskUsage DiskFree([Description("Alias del servidor.")] string target) => …;
}
```

El anfitrión construye el catálogo y recibe las herramientas ya envueltas:

```csharp
var catalog = new ToolCatalogBuilder { AuditSink = new JsonLinesAuditSink(auditPath) }
    .AddSkill(new DiskSkill())
    .Build();

var tools = catalog.CreateFunctions(() => new InvocationContext(user, "ollama", model, conversationId));
// tools va a ChatOptions.Tools de cualquier IChatClient; para MCP, catalog.CreateMcpTools(...).
```

## Compilar y probar

Requiere el SDK de .NET 10 o posterior.

```powershell
dotnet build aLX.IA.slnx
```

```powershell
dotnet test --solution aLX.IA.slnx
```
