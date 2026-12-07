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
| `src/aLX.IA.Files` | Habilidad de ficheros: listar, leer y buscar texto (también dentro de PDF, Excel y Word), y leer PDF (también escaneados, con un modelo con visión), Excel, Word e imágenes, en raíces permitidas | Hecho |
| `src/aLX.IA.Database` | Habilidad de PostgreSQL: listar y describir tablas y ejecutar consultas de solo lectura | Hecho, pendiente de probar contra el VPS |
| `src/aLX.IA.Http` | Habilidad HTTP: `GET` a API permitidas, sin salir de su dirección base | Hecho |
| `aLX.IA.Ssh` | La última habilidad de la v1 | Pendiente |
| `samples/aLX.IA.Console` | Anfitrión de prueba con Ollama y Claude | Hecho, con la habilidad de ficheros |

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

## Probar con la consola

La consola ofrece las herramientas de ficheros a un modelo y enseña cada llamada que hace. El
destino `proyecto` es la carpeta desde la que se lanza, así que conviene lanzarla desde la raíz
del repositorio.

Con Ollama (necesita `ollama serve` en marcha y el modelo descargado):

```powershell
dotnet run --project samples/aLX.IA.Console
```

Con Claude (necesita la variable de entorno `ANTHROPIC_API_KEY`):

```powershell
dotnet run --project samples/aLX.IA.Console -- --Provider anthropic
```

Otros ajustes van igual por línea de comandos (`--Ollama:Model gemma4:26b`,
`--Anthropic:Model claude-opus-5-5`) o en un `appsettings.Local.json` junto al `appsettings.json`
de la consola, que no se versiona. Ahí se añaden más destinos de ficheros:

```json
{ "Files": { "Targets": { "notas": { "Root": "C:/ruta/a/notas", "Description": "Mis notas" } } } }
```

Por defecto los listados, árboles y búsquedas recorren todo. Si quieres que dejen fuera algo, lo
indicas tú: `Files:IgnoredNames` para todos los destinos o `IgnoredNames` dentro de uno, por ejemplo
`"IgnoredNames": ["bin", "obj"]`. El modelo ve esa lista en `file_list_targets` y puede incluir lo
omitido en una llamada concreta (`includeIgnored`). Aparte, los nombres sensibles (`.git`, `.env`,
claves) quedan fuera siempre, por seguridad.

Cada llamada queda en `%LOCALAPPDATA%\aLXIA\audit.jsonl`, una línea JSON por llamada.

### Bases de datos

La cadena de conexión nunca va en un fichero: se guarda en una variable de entorno, y en la
configuración solo va su nombre.

```json
{ "Database": { "Targets": { "vps": { "ConnectionStringVariable": "ALXIA_PG_VPS", "Description": "Base de pruebas del VPS" } } } }
```

```powershell
$env:ALXIA_PG_VPS = "Host=mi-vps;Database=gmao;Username=alxia_lector;Password=..."
```

El usuario debería ser un rol que solo pueda leer: el script está en
[`docs/sql/rol-solo-lectura.sql`](docs/sql/rol-solo-lectura.sql). Las pruebas de integración usan la
variable `ALXIA_TEST_PG` con la misma forma; sin ella se omiten.

### API HTTP

Cada API es una dirección base; el modelo solo pide rutas bajo ella. Los valores de las cabeceras
(tokens) van en variables de entorno, y en la configuración solo su nombre.

```json
{ "Http": { "Targets": { "gmao": { "BaseAddress": "https://mi-vps/api/v1/", "Description": "API de la GMAO", "HeaderVariables": { "Authorization": "ALXIA_GMAO_TOKEN" } } } } }
```
