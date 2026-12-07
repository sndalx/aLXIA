namespace aLX.IA.Policy;

public enum PolicyOutcome
{
    Allow,
    Deny,

    /// <summary>A person must approve the call. Treated as a denial until approvals exist (ADR-0003).</summary>
    RequiresApproval,
}

/// <summary>The decision of a policy, with the reason that goes to the audit log and to the model.</summary>
public sealed record PolicyDecision(PolicyOutcome Outcome, string? Reason = null)
{
    public static PolicyDecision Allow { get; } = new(PolicyOutcome.Allow);

    public static PolicyDecision Deny(string reason) => new(PolicyOutcome.Deny, reason);

    public static PolicyDecision RequiresApproval(string reason) => new(PolicyOutcome.RequiresApproval, reason);
}

/// <summary>A tool call as the policy sees it, before anything runs.</summary>
/// <param name="Tool">The tool being called.</param>
/// <param name="Target">The alias in the <c>target</c> argument, if the tool has one.</param>
/// <param name="Arguments">The arguments exactly as the model sent them.</param>
/// <param name="Context">Who is behind the call.</param>
public sealed record ToolRequest(
    ToolDescriptor Tool,
    string? Target,
    IReadOnlyDictionary<string, object?> Arguments,
    InvocationContext Context);

/// <summary>Decides whether a tool call may run. It never depends on the model or the prompt.</summary>
public interface IToolPolicy
{
    ValueTask<PolicyDecision> EvaluateAsync(ToolRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// The default policy: read tools are allowed, anything that writes requires an approval that v1
/// cannot give.
/// </summary>
public sealed class ReadOnlyToolPolicy : IToolPolicy
{
    public ValueTask<PolicyDecision> EvaluateAsync(ToolRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new(request.Tool.Effect == ToolEffect.Read
            ? PolicyDecision.Allow
            : PolicyDecision.RequiresApproval(
                $"Tool '{request.Tool.Name}' has effect {request.Tool.Effect} and only read tools may run."));
    }
}
