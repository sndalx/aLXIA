using System.Text.Json;
using Microsoft.Extensions.AI;

namespace aLX.IA;

/// <summary>
/// A tool as hosts receive it: an <see cref="AIFunction"/> whose every invocation goes through the
/// policy and the audit log. It deliberately does not expose the function it wraps.
/// </summary>
public sealed class GovernedFunction : AIFunction
{
    private readonly AIFunction _inner;
    private readonly ToolPipeline _pipeline;
    private readonly Func<InvocationContext> _contextProvider;

    internal GovernedFunction(
        ToolDescriptor descriptor,
        AIFunction inner,
        ToolPipeline pipeline,
        Func<InvocationContext> contextProvider)
    {
        Descriptor = descriptor;
        _inner = inner;
        _pipeline = pipeline;
        _contextProvider = contextProvider;
    }

    public ToolDescriptor Descriptor { get; }

    public override string Name => Descriptor.Name;

    public override string Description => Descriptor.Description;

    public override JsonElement JsonSchema => _inner.JsonSchema;

    public override JsonSerializerOptions JsonSerializerOptions => _inner.JsonSerializerOptions;

    protected override ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var context = _contextProvider()
            ?? throw new InvalidOperationException("The host returned no invocation context.");

        return _pipeline.InvokeAsync(Descriptor, _inner, arguments, context, cancellationToken);
    }
}
