using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using aLX.IA.Audit;
using aLX.IA.Policy;
using Microsoft.Extensions.AI;

namespace aLX.IA;

/// <summary>
/// The only path to a tool: authorize, execute, bound the result and audit (ADR-0002, ADR-0003).
/// </summary>
internal sealed class ToolPipeline(
    IToolPolicy policy,
    IAuditSink audit,
    ToolCatalogOptions options,
    TimeProvider timeProvider)
{
    private const string TargetArgument = "target";

    public async ValueTask<object?> InvokeAsync(
        ToolDescriptor tool,
        AIFunction inner,
        AIFunctionArguments arguments,
        InvocationContext context,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var snapshot = new Dictionary<string, object?>(arguments, StringComparer.Ordinal);
        var baseRecord = new AuditRecord
        {
            Timestamp = timeProvider.GetUtcNow(),
            User = context.User,
            Provider = context.Provider,
            Model = context.Model,
            ConversationId = context.ConversationId,
            Tool = tool.Name,
            Effect = tool.Effect,
            Target = ReadTarget(snapshot),
            Arguments = JsonSerializer.SerializeToElement(snapshot, ToolJson.Options),
            Outcome = AuditOutcome.Failed,
            DurationMs = 0,
        };

        PolicyDecision decision;
        try
        {
            decision = await policy
                .EvaluateAsync(new ToolRequest(tool, baseRecord.Target, snapshot, context), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A policy that cannot decide is a denial: nothing runs.
            await WriteBestEffortAsync(Finish(baseRecord, started, Describe(ex), ex.GetType().Name)).ConfigureAwait(false);
            throw;
        }

        baseRecord = baseRecord with { Decision = decision.Outcome, Reason = decision.Reason };

        if (decision.Outcome != PolicyOutcome.Allow)
        {
            var code = decision.Outcome == PolicyOutcome.RequiresApproval ? ToolError.ApprovalRequired : ToolError.Denied;
            var message = decision.Reason ?? "The call is not allowed.";
            await WriteAsync(Finish(baseRecord, started, AuditOutcome.Denied, code)).ConfigureAwait(false);
            return Error(code, message);
        }

        object? result;
        try
        {
            result = await inner.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (ToolException ex)
        {
            await WriteAsync(Finish(baseRecord, started, AuditOutcome.Error, ex.Code)).ConfigureAwait(false);
            return Error(ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            await WriteBestEffortAsync(Finish(baseRecord, started, Describe(ex), ex.GetType().Name)).ConfigureAwait(false);
            throw;
        }

        // Media (an image) goes to the model as content, not as JSON text, with its own size limit.
        if (ToolMedia.TryGet(result, out var contents))
        {
            var (mediaBytes, mediaHash) = ToolMedia.Measure(contents);
            if (mediaBytes > options.MaxMediaBytes)
            {
                await WriteAsync(Finish(baseRecord, started, AuditOutcome.Error, ToolError.ResultTooLarge)).ConfigureAwait(false);
                return Error(
                    ToolError.ResultTooLarge,
                    $"The media has {mediaBytes} bytes and the limit is {options.MaxMediaBytes}.");
            }

            await WriteAsync(Finish(baseRecord, started, AuditOutcome.Ok, errorCode: null) with
            {
                Result = new AuditResultSummary(mediaBytes, contents.Count, Truncated: false, mediaHash),
            }).ConfigureAwait(false);

            return contents;
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(result, ToolJson.Options);
        if (bytes.Length > options.MaxResultBytes)
        {
            await WriteAsync(Finish(baseRecord, started, AuditOutcome.Error, ToolError.ResultTooLarge)).ConfigureAwait(false);
            return Error(
                ToolError.ResultTooLarge,
                $"The result has {bytes.Length} bytes and the limit is {options.MaxResultBytes}. Narrow the request.");
        }

        var bounded = result as IBoundedResult;
        var summary = new AuditResultSummary(
            bytes.Length,
            bounded?.ItemCount,
            bounded?.Truncated ?? false,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));

        // If the audit line cannot be written the result is not returned: no audit, no data.
        await WriteAsync(Finish(baseRecord, started, AuditOutcome.Ok, errorCode: null) with { Result = summary })
            .ConfigureAwait(false);

        return ToElement(bytes);
    }

    private static string? ReadTarget(Dictionary<string, object?> arguments) =>
        arguments.TryGetValue(TargetArgument, out var value)
            ? value switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
                _ => null,
            }
            : null;

    private static AuditOutcome Describe(Exception exception) =>
        exception is OperationCanceledException ? AuditOutcome.Canceled : AuditOutcome.Failed;

    private static AuditRecord Finish(AuditRecord record, long started, AuditOutcome outcome, string? errorCode) =>
        record with
        {
            Outcome = outcome,
            ErrorCode = errorCode,
            DurationMs = Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 3),
        };

    private static JsonElement Error(string code, string message) =>
        JsonSerializer.SerializeToElement(new ToolErrorResult(new ToolError(code, message)), ToolJson.Options);

    private static JsonElement ToElement(byte[] utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json);
        return JsonElement.ParseValue(ref reader);
    }

    private ValueTask WriteAsync(AuditRecord record) => audit.WriteAsync(record, CancellationToken.None);

    /// <summary>Used when an exception is already on its way out, so an audit failure does not hide it.</summary>
    private async ValueTask WriteBestEffortAsync(AuditRecord record)
    {
        try
        {
            await audit.WriteAsync(record, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The original exception is the one the caller must see.
        }
    }
}
