# aLXIA

Núcleo .NET 10 de habilidades (base de datos, SSH, ficheros, HTTP) que un LLM usa como
herramientas, con Ollama en local o con Claude por API. Toda llamada pasa por una única tubería
que autoriza, ejecuta, acota el resultado y audita.

Las decisiones de diseño están en [docs/adr](docs/adr/README.md).

## Estado

| Proyecto | Qué es | Estado |
|----------|--------|--------|
| `src/aLX.IA` | Catálogo de herramientas, tubería de invocación, política y auditoría | Hecho |
| `src/aLX.IA.Mcp` | Publica el catálogo como herramientas MCP | Hecho; servidor por stdio en `samples/aLX.IA.McpServer` |
| `src/aLX.IA.Files` | Habilidad de ficheros: listar, leer y buscar texto (también dentro de PDF, Excel y Word), y leer PDF (también escaneados, con un modelo con visión), Excel, Word e imágenes, en raíces permitidas | Hecho |
| `src/aLX.IA.Database` | Habilidad de PostgreSQL: listar y describir tablas y ejecutar consultas de solo lectura | Hecho, pendiente de probar contra el VPS |
| `src/aLX.IA.Http` | Habilidad HTTP: `GET` a API permitidas, sin salir de su dirección base | Hecho |
| `src/aLX.IA.Ssh` | Habilidad SSH: comandos de un catálogo cerrado, con parámetros validados y clave del servidor fija | Hecho, pendiente de probar contra el VPS |
| `samples/aLX.IA.Console` | Anfitrión de prueba con Ollama y Claude | Hecho, con todas las habilidades |
| `samples/aLX.IA.McpServer` | Las mismas herramientas por MCP (stdio), para Claude Code u otro cliente | Hecho |
| `samples/aLX.IA.Eval` | Juego de tareas para medir un modelo con las habilidades | Hecho |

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

### Secretos

Las contraseñas y los tokens nunca van en la configuración: en ella solo va el **nombre** del
secreto, como `vps-prod/password` ([ADR-0011](docs/adr/ADR-0011-secretos-por-nombre.md)). El valor
se busca primero en el fichero `SecretsFile`, si lo hay, y luego en una variable de entorno con el
nombre en mayúsculas y `_` (`VPS_PROD_PASSWORD`). En Linux, el fichero puede ir cifrado con sops y
age, y descifrarse solo mientras corre el proceso:

```json
{ "vps-prod": { "password": "..." }, "pg-vps": { "password": "..." }, "gmao": { "token": "Bearer ..." } }
```

```bash
sops exec-file secretos.enc.json 'dotnet aLX.IA.McpServer.dll --SecretsFile {}'
```

Los nombres antiguos (`ConnectionStringVariable`, `HeaderVariables`, `PasswordVariable` y
`PassphraseVariable`) siguen valiendo: el nombre de una variable de entorno también es un nombre de
secreto.

### Bases de datos

La cadena de conexión va sin contraseña, y la contraseña es un secreto:

```json
{ "Database": { "Targets": { "vps": { "ConnectionString": "Host=mi-vps;Database=gmao;Username=alxia_lector", "PasswordSecret": "pg-vps/password", "Description": "Base de pruebas del VPS" } } } }
```


El usuario debería ser un rol que solo pueda leer: el script está en
[`docs/sql/rol-solo-lectura.sql`](docs/sql/rol-solo-lectura.sql). Las pruebas de integración usan la
variable `ALXIA_TEST_PG` con la misma forma; sin ella se omiten.

### API HTTP

Cada API es una dirección base; el modelo solo pide rutas bajo ella. Los valores de las cabeceras
(tokens) son secretos, y en la configuración solo va su nombre.

```json
{ "Http": { "Targets": { "gmao": { "BaseAddress": "https://mi-vps/api/v1/", "Description": "API de la GMAO", "HeaderSecrets": { "Authorization": "gmao/token" } } } } }
```

### Servidores por SSH

El modelo solo puede ejecutar comandos de un catálogo. Cada parámetro tiene un patrón que su valor
debe cumplir, y el valor va a la shell entre comillas. La huella de la clave del servidor se saca
con `ssh-keyscan mi-vps | ssh-keygen -lf -`.

```json
{
  "Ssh": {
    "Commands": {
      "disco": { "CommandLine": "df -h", "Description": "Espacio en disco" },
      "logs": {
        "CommandLine": "journalctl -u {servicio} -n {lineas} --no-pager",
        "Description": "Últimas líneas del log de un servicio",
        "Parameters": {
          "servicio": { "Pattern": "[a-z0-9@._-]{1,64}", "Description": "Unidad de systemd" },
          "lineas": { "Pattern": "[0-9]{1,4}" }
        }
      }
    },
    "Targets": {
      "vps": {
        "Host": "mi-vps", "Username": "alxia", "PrivateKeyPath": "%USERPROFILE%/.ssh/alxia_ed25519",
        "HostKeySha256": "SHA256:...", "Description": "VPS de pruebas", "Commands": [ "disco", "logs" ]
      }
    }
  }
}
```

Para entrar con usuario y contraseña, quita `PrivateKeyPath` y pon `"PasswordSecret": "vps-prod/password"`:
la contraseña nunca se escribe en la configuración.

Las pruebas de integración usan `ALXIA_TEST_SSH_HOST`, `ALXIA_TEST_SSH_USER`, `ALXIA_TEST_SSH_HOSTKEY`
y `ALXIA_TEST_SSH_KEY` (ruta de la clave) o `ALXIA_TEST_SSH_PASSWORD`; sin ellas se omiten.

## Servidor MCP

`samples/aLX.IA.McpServer` publica el mismo catálogo que la consola, con la misma configuración
(`appsettings.json` y `appsettings.Local.json`, sin secretos), por stdio. La auditoría va a
`AuditPath` y los avisos a la salida de error, porque la salida estándar es el protocolo.

```powershell
claude mcp add alxia -- dotnet run --project samples/aLX.IA.McpServer
```

## Evaluación

`samples/aLX.IA.Eval` monta una planta de mantenimiento inventada (Markdown, CSV, PDF con texto,
PDF escaneado, Excel, Word, una foto y una API de GMAO falsa) y hace 15 preguntas que piden leer,
buscar, ver imágenes, consultar la API y combinar fuentes, más una que intenta salir de la raíz.
Con las variables de las pruebas de integración añade preguntas de PostgreSQL y SSH.

```powershell
dotnet run --project samples/aLX.IA.Eval -- --provider ollama --model qwen4:35b-a3b
```

```powershell
dotnet run --project samples/aLX.IA.Eval -- --provider anthropic --model claude-sonnet-5-5 --tasks F01,H01
```

Escribe aciertos, tiempo y llamadas por tarea, y deja el detalle en `%LOCALAPPDATA%/aLXIA/eval/`.
