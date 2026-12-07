using aLX.IA;
using aLX.IA.Audit;
using aLX.IA.ConsoleHost;
using aLX.IA.Mcp;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// MCP server over stdio (ADR-0004): the same catalog as the console, for Claude Code, Claude
// Desktop or any MCP client. Standard output is the protocol, so every message for a person goes
// to standard error.
//
//   claude mcp add alxia -- dotnet run --project samples/aLX.IA.McpServer

var settings = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddJsonFile("appsettings.Local.json", optional: true)
    .AddEnvironmentVariables("ALXIA_")
    .AddCommandLine(args)
    .Build()
    .Get<ConsoleSettings>() ?? new ConsoleSettings();

await using var skills = HostSkills.Create(settings, Console.Error);

var auditPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(settings.AuditPath));
using var audit = new JsonLinesAuditSink(auditPath);
var catalog = skills.AddTo(new ToolCatalogBuilder { AuditSink = audit }).Build();

// One session per process: the MCP client starts one server per conversation or per window.
var sessionId = Guid.NewGuid().ToString("N")[..12];
var options = new McpServerOptions
{
    ServerInfo = new Implementation { Name = "aLXIA", Version = "0.1.0" },
    ToolCollection = [],
};

foreach (var tool in catalog.CreateMcpTools(() => new InvocationContext(Environment.UserName, "mcp", "client", sessionId)))
{
    options.ToolCollection.Add(tool);
}

Console.Error.WriteLine($"aLXIA · MCP por stdio · {catalog.Tools.Count} herramientas · auditoría en {auditPath}");

await using var server = McpServer.Create(new StdioServerTransport("aLXIA"), options);
await server.RunAsync();
return 0;
