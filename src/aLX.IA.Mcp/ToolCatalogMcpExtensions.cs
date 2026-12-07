using ModelContextProtocol.Server;

namespace aLX.IA.Mcp;

public static class ToolCatalogMcpExtensions
{
    /// <summary>
    /// Creates the MCP tools of a catalog. Each one wraps a <see cref="GovernedFunction"/>, so a call
    /// that arrives over MCP goes through the same policy and audit as one made in process.
    /// </summary>
    /// <param name="catalog">The catalog to publish.</param>
    /// <param name="contextProvider">Called on every invocation to learn who is behind the call.</param>
    public static IReadOnlyList<McpServerTool> CreateMcpTools(
        this ToolCatalog catalog,
        Func<InvocationContext> contextProvider)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return
        [
            .. catalog.CreateFunctions(contextProvider).Select(function => McpServerTool.Create(
                function,
                new McpServerToolCreateOptions
                {
                    ReadOnly = function.Descriptor.Effect == ToolEffect.Read,
                    Destructive = function.Descriptor.Effect == ToolEffect.Destructive,
                })),
        ];
    }
}
