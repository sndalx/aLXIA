namespace aLX.IA;

/// <summary>
/// The structured answer the model gets instead of a result when a call is denied or fails in a
/// foreseen way, so it can correct the call.
/// </summary>
public sealed record ToolError(string Code, string Message)
{
    public const string Denied = "denied";
    public const string ApprovalRequired = "approval_required";
    public const string ResultTooLarge = "result_too_large";
}

/// <summary>The envelope a <see cref="ToolError"/> travels in: <c>{"error":{"code":…,"message":…}}</c>.</summary>
public sealed record ToolErrorResult(ToolError Error);

/// <summary>
/// Thrown by a skill for a foreseen failure (unknown target, invalid argument, timeout). The
/// pipeline turns it into a <see cref="ToolError"/> for the model. The message must not contain
/// secrets, host names or connection details.
/// </summary>
public sealed class ToolException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
