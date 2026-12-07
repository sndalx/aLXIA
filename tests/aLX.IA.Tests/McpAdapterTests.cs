using System.IO.Pipelines;
using System.Text.Json;
using aLX.IA.Audit;
using aLX.IA.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace aLX.IA.Tests;

/// <summary>
/// The assumption ADR-0002 left to verify: the MCP SDK publishes the governed functions as they
/// are, so a call over MCP goes through the same policy and audit.
/// </summary>
public class McpAdapterTests
{
    [Fact]
    public async Task Calls_over_mcp_go_through_policy_and_audit()
    {
        var ct = TestContext.Current.CancellationToken;
        var skill = new FakeSkill();
        var audit = new MemoryAuditSink();
        var catalog = new ToolCatalogBuilder { AuditSink = audit }.AddSkill(skill).Build();
        var context = new InvocationContext("alexander", "mcp", "unknown", "mcp-session");

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var options = new McpServerOptions { ToolCollection = [] };
        foreach (var tool in catalog.CreateMcpTools(() => context))
        {
            options.ToolCollection.Add(tool);
        }

        await using var serverTransport = new StreamServerTransport(
            clientToServer.Reader.AsStream(),
            serverToClient.Writer.AsStream());
        await using var server = McpServer.Create(serverTransport, options);
        var serverRun = server.RunAsync(ct);

        await using var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: ct);

        var tools = await client.ListToolsAsync(cancellationToken: ct);
        Assert.Equal(catalog.Tools.Select(t => t.Name).Order(), tools.Select(t => t.Name).Order());

        var echoTool = tools.Single(t => t.Name == "fake_echo");
        Assert.Equal("Devuelve el texto recibido.", echoTool.Description);
        Assert.True(echoTool.ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.False(tools.Single(t => t.Name == "fake_write").ProtocolTool.Annotations?.ReadOnlyHint);

        var echo = await client.CallToolAsync(
            "fake_echo",
            new Dictionary<string, object?> { ["target"] = "srv-pruebas", ["text"] = "hola" },
            cancellationToken: ct);
        Assert.Contains("srv-pruebas: hola", Text(echo), StringComparison.Ordinal);

        var write = await client.CallToolAsync(
            "fake_write",
            new Dictionary<string, object?> { ["text"] = "x" },
            cancellationToken: ct);
        using var denial = JsonDocument.Parse(Text(write));
        Assert.Equal(ToolError.ApprovalRequired, denial.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(0, skill.WriteCalls);

        Assert.Equal(2, audit.Records.Count);
        Assert.All(audit.Records, record => Assert.Equal("mcp", record.Provider));
        Assert.Equal(AuditOutcome.Ok, audit.Records[0].Outcome);
        Assert.Equal("srv-pruebas", audit.Records[0].Target);
        Assert.Equal(AuditOutcome.Denied, audit.Records[1].Outcome);

        await client.DisposeAsync();
        await server.DisposeAsync();
        await serverRun.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
    }

    [Fact]
    public async Task An_image_over_mcp_arrives_as_an_image_block()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new ToolCatalogBuilder { AuditSink = new MemoryAuditSink() }.AddSkill(new FakeSkill()).Build();
        var context = new InvocationContext("alexander", "mcp", "unknown", "mcp-session");
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var options = new McpServerOptions { ToolCollection = [] };
        foreach (var tool in catalog.CreateMcpTools(() => context))
        {
            options.ToolCollection.Add(tool);
        }

        await using var serverTransport = new StreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        await using var server = McpServer.Create(serverTransport, options);
        var serverRun = server.RunAsync(ct);
        await using var client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()),
            cancellationToken: ct);

        var result = await client.CallToolAsync("fake_image", new Dictionary<string, object?>(), cancellationToken: ct);

        var image = Assert.Single(result.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Contains("Una imagen.", Text(result), StringComparison.Ordinal);

        await client.DisposeAsync();
        await server.DisposeAsync();
        await serverRun.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
    }

    private static string Text(CallToolResult result) =>
        string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
}
