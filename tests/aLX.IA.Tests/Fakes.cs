using System.ComponentModel;
using aLX.IA.Audit;

namespace aLX.IA.Tests;

public sealed record Rows(IReadOnlyList<string> Items, bool Truncated) : IBoundedResult
{
    public int? ItemCount => Items.Count;
}

public sealed class FakeSkill
{
    public int WriteCalls { get; private set; }

    [Tool("fake_echo", ToolEffect.Read)]
    [Description("Devuelve el texto recibido.")]
    public string Echo(
        [Description("Alias del destino.")] string target,
        [Description("Texto a devolver.")] string text) => $"{target}: {text}";

    [Tool("fake_rows", ToolEffect.Read)]
    [Description("Devuelve filas de ejemplo.")]
    public Rows GetRows([Description("Número de filas.")] int count) =>
        new([.. Enumerable.Range(1, count).Select(i => $"fila {i}")], Truncated: true);

    [Tool("fake_write", ToolEffect.Write)]
    [Description("Escribe algo.")]
    public string Write([Description("Texto a escribir.")] string text)
    {
        WriteCalls++;
        return text;
    }

    [Tool("fake_unknown_target", ToolEffect.Read)]
    [Description("Falla de forma prevista.")]
    public string UnknownTarget() => throw new ToolException("unknown_target", "El destino no existe.");

    [Tool("fake_crash", ToolEffect.Read)]
    [Description("Falla de forma imprevista.")]
    public string Crash() => throw new InvalidOperationException("boom");

    [Tool("fake_big", ToolEffect.Read)]
    [Description("Devuelve un resultado enorme.")]
    public string Big() => new('x', 5_000);

    [Tool("fake_image", ToolEffect.Read)]
    [Description("Devuelve una imagen.")]
    public IList<Microsoft.Extensions.AI.AIContent> Image() =>
    [
        new Microsoft.Extensions.AI.TextContent("Una imagen."),
        new Microsoft.Extensions.AI.DataContent(new byte[2_000], "image/png"),
    ];
}

public sealed class MemoryAuditSink : IAuditSink
{
    public List<AuditRecord> Records { get; } = [];

    public bool Fail { get; set; }

    public ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new IOException("audit unavailable");
        }

        lock (Records)
        {
            Records.Add(record);
        }

        return ValueTask.CompletedTask;
    }
}

internal static class TestCatalog
{
    public static readonly InvocationContext Context = new("alexander", "ollama", "qwen4:35b-a3b", "conv-1");

    public static (IReadOnlyDictionary<string, GovernedFunction> Functions, FakeSkill Skill, MemoryAuditSink Audit) Create(
        Action<ToolCatalogBuilder>? configure = null)
    {
        var skill = new FakeSkill();
        var audit = new MemoryAuditSink();
        var builder = new ToolCatalogBuilder { AuditSink = audit };
        builder.Options.MaxResultBytes = 1_000;
        builder.AddSkill(skill);
        configure?.Invoke(builder);

        var functions = builder.Build().CreateFunctions(() => Context).ToDictionary(f => f.Name);
        return (functions, skill, audit);
    }
}
