using System.Text;
using System.Text.Json;

namespace aLX.IA.Audit;

/// <summary>
/// Appends each record as one JSON line to a file. The file is sensitive (it holds complete
/// arguments) and belongs outside the repository.
/// </summary>
public sealed class JsonLinesAuditSink : IAuditSink, IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonLinesAuditSink(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
    }

    public async ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        var line = JsonSerializer.Serialize(record, ToolJson.Options) + "\n";

        // The line is written even if the call was canceled: a call that happened must leave a trace.
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await File.AppendAllTextAsync(_path, line, Utf8NoBom, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
