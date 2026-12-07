using aLX.IA.Audit;

namespace aLX.IA.ConsoleHost;

/// <summary>Writes each record to the real sink and then shows the call on screen.</summary>
internal sealed class ConsoleAuditSink(IAuditSink inner) : IAuditSink
{
    public async ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken)
    {
        await inner.WriteAsync(record, cancellationToken);

        var detail = record.Outcome == AuditOutcome.Ok && record.Result is { } result
            ? $"{result.Bytes} bytes{(result.Truncated ? ", truncado" : "")}"
            : record.ErrorCode ?? record.Reason ?? "";

        var color = Console.ForegroundColor;
        Console.ForegroundColor = record.Outcome == AuditOutcome.Ok ? ConsoleColor.DarkGray : ConsoleColor.DarkYellow;
        Console.WriteLine();
        Console.WriteLine(
            $"  [{record.Tool} {record.Arguments.GetRawText()}] {record.Outcome.ToString().ToLowerInvariant()}: {detail} ({record.DurationMs:0} ms)");
        Console.ForegroundColor = color;
    }
}
