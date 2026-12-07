namespace aLX.IA;

/// <summary>
/// Who is behind a tool call. The host supplies it; the pipeline uses it to decide and to audit.
/// </summary>
/// <param name="User">The person the host is acting for.</param>
/// <param name="Provider">The model provider in use, such as <c>ollama</c>, <c>anthropic</c> or <c>mcp</c>.</param>
/// <param name="Model">The model identifier, or <c>unknown</c> when the host cannot tell (an MCP client).</param>
/// <param name="ConversationId">Groups the calls of one conversation in the audit log.</param>
public sealed record InvocationContext(string User, string Provider, string Model, string ConversationId);
