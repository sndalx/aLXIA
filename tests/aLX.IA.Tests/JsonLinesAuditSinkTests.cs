using System.Text.Json;
using aLX.IA.Audit;
using Microsoft.Extensions.AI;

namespace aLX.IA.Tests;

public class JsonLinesAuditSinkTests
{
    [Fact]
    public async Task Each_call_is_one_json_line()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Combine(Path.GetTempPath(), "alxia-tests", $"{Guid.NewGuid():N}", "audit.jsonl");
        try
        {
            using var sink = new JsonLinesAuditSink(path);
            var catalog = new ToolCatalogBuilder { AuditSink = sink }.AddSkill(new FakeSkill()).Build();
            var functions = catalog.CreateFunctions(() => TestCatalog.Context).ToDictionary(f => f.Name);

            await functions["fake_echo"].InvokeAsync(
                new AIFunctionArguments { ["target"] = "srv", ["text"] = "línea 1\nlínea 2" }, ct);
            await functions["fake_write"].InvokeAsync(new AIFunctionArguments { ["text"] = "x" }, ct);

            var lines = await File.ReadAllLinesAsync(path, ct);
            Assert.Equal(2, lines.Length);

            using var first = JsonDocument.Parse(lines[0]);
            Assert.Equal("fake_echo", first.RootElement.GetProperty("tool").GetString());
            Assert.Equal("ok", first.RootElement.GetProperty("outcome").GetString());
            Assert.Equal("allow", first.RootElement.GetProperty("decision").GetString());
            Assert.Equal("línea 1\nlínea 2", first.RootElement.GetProperty("arguments").GetProperty("text").GetString());
            Assert.Contains("línea", lines[0], StringComparison.Ordinal);
            Assert.False(first.RootElement.GetProperty("result").TryGetProperty("value", out _));

            using var second = JsonDocument.Parse(lines[1]);
            Assert.Equal("denied", second.RootElement.GetProperty("outcome").GetString());
            Assert.Equal("requires_approval", second.RootElement.GetProperty("decision").GetString());
            Assert.Equal("write", second.RootElement.GetProperty("effect").GetString());
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
