using System.Text.Json;
using aLX.IA.Policy;

namespace aLX.IA.Audit;

public enum AuditOutcome
{
    /// <summary>The tool ran and its result went back to the model.</summary>
    Ok,

    /// <summary>The policy did not allow the call. Nothing ran.</summary>
    Denied,

    /// <summary>A foreseen failure, returned to the model as a <see cref="ToolError"/>.</summary>
    Error,

    /// <summary>An unforeseen exception.</summary>
    Failed,

    Canceled,
}

/// <summary>Size and fingerprint of a result. The result itself is never stored (ADR-0003).</summary>
public sealed record AuditResultSummary(int Bytes, int? ItemCount, bool Truncated, string Sha256);

/// <summary>One line of the audit log: one tool call, allowed or not.</summary>
public sealed record AuditRecord
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string User { get; init; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public required string ConversationId { get; init; }
    public required string Tool { get; init; }
    public required ToolEffect Effect { get; init; }
    public string? Target { get; init; }

    /// <summary>The complete arguments, as the model sent them.</summary>
    public required JsonElement Arguments { get; init; }

    /// <summary>The policy decision, or null when the policy itself failed.</summary>
    public PolicyOutcome? Decision { get; init; }
    public string? Reason { get; init; }
    public required AuditOutcome Outcome { get; init; }

    /// <summary>The <see cref="ToolError"/> code, or the exception type name for a failure.</summary>
    public string? ErrorCode { get; init; }
    public required double DurationMs { get; init; }
    public AuditResultSummary? Result { get; init; }
}

/// <summary>Where audit records go. A sink that throws makes the call fail: no audit, no result.</summary>
public interface IAuditSink
{
    ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken);
}
