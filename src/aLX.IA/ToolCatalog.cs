using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;
using aLX.IA.Audit;
using aLX.IA.Policy;
using Microsoft.Extensions.AI;

namespace aLX.IA;

public sealed class ToolCatalogOptions
{
    /// <summary>
    /// Largest serialized result a tool may return. A bigger one becomes a <c>result_too_large</c>
    /// error, so one call cannot flood the context of a small local model.
    /// </summary>
    public int MaxResultBytes { get; set; } = 64 * 1024;

    /// <summary>
    /// Largest media (an image) a tool may return. It travels as content, not as JSON text, so it
    /// has its own limit. The default follows the per-image limit of the Claude API.
    /// </summary>
    public int MaxMediaBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>
/// The tools of the registered skills. Hosts get them only as <see cref="GovernedFunction"/>.
/// </summary>
public sealed class ToolCatalog
{
    private readonly IReadOnlyList<(ToolDescriptor Descriptor, AIFunction Inner)> _tools;
    private readonly ToolPipeline _pipeline;

    internal ToolCatalog(IReadOnlyList<(ToolDescriptor, AIFunction)> tools, ToolPipeline pipeline)
    {
        _tools = tools;
        _pipeline = pipeline;
        Tools = [.. tools.Select(tool => tool.Item1)];
    }

    public IReadOnlyList<ToolDescriptor> Tools { get; }

    /// <summary>Creates the functions a host offers to a model.</summary>
    /// <param name="contextProvider">Called on every invocation to learn who is behind the call.</param>
    public IReadOnlyList<GovernedFunction> CreateFunctions(Func<InvocationContext> contextProvider)
    {
        ArgumentNullException.ThrowIfNull(contextProvider);

        return [.. _tools.Select(tool => new GovernedFunction(tool.Descriptor, tool.Inner, _pipeline, contextProvider))];
    }
}

public sealed partial class ToolCatalogBuilder
{
    private readonly List<(ToolDescriptor Descriptor, AIFunction Inner)> _tools = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    public ToolCatalogOptions Options { get; } = new();

    /// <summary>The policy. Read-only unless replaced.</summary>
    public IToolPolicy Policy { get; set; } = new ReadOnlyToolPolicy();

    /// <summary>Where audit records go. Required: a catalog without audit cannot be built.</summary>
    public IAuditSink? AuditSink { get; set; }

    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Registers every public method of <paramref name="skill"/> marked with <see cref="ToolAttribute"/>.</summary>
    public ToolCatalogBuilder AddSkill(object skill)
    {
        ArgumentNullException.ThrowIfNull(skill);

        var type = skill.GetType();
        var methods = type
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => (Method: method, Tool: method.GetCustomAttribute<ToolAttribute>()))
            .Where(pair => pair.Tool is not null)
            .OrderBy(pair => pair.Tool!.Name, StringComparer.Ordinal)
            .ToList();

        if (methods.Count == 0)
        {
            throw new ArgumentException($"{type.Name} has no public method marked with [Tool].", nameof(skill));
        }

        foreach (var (method, tool) in methods)
        {
            var name = tool!.Name;
            if (!ToolName().IsMatch(name))
            {
                throw new ArgumentException(
                    $"Tool name '{name}' on {type.Name}.{method.Name} must be snake_case with a skill prefix, such as 'db_query'.",
                    nameof(skill));
            }

            if (!_names.Add(name))
            {
                throw new ArgumentException($"Tool name '{name}' is registered twice.", nameof(skill));
            }

            var description = method.GetCustomAttribute<DescriptionAttribute>()?.Description;
            if (string.IsNullOrWhiteSpace(description))
            {
                throw new ArgumentException(
                    $"Tool '{name}' on {type.Name}.{method.Name} needs a [Description]: it is what the model reads.",
                    nameof(skill));
            }

            var inner = AIFunctionFactory.Create(method, skill, new AIFunctionFactoryOptions
            {
                Name = name,
                Description = description,
                SerializerOptions = ToolJson.Options,

                // The pipeline needs the result as the skill returned it, to see its limits and to serialize it once.
                MarshalResult = static (result, _, _) => new ValueTask<object?>(result),
            });

            _tools.Add((new ToolDescriptor(name, name[..name.IndexOf('_')], description, tool.Effect), inner));
        }

        return this;
    }

    public ToolCatalog Build()
    {
        if (AuditSink is null)
        {
            throw new InvalidOperationException("An audit sink is required: no tool runs without audit.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.MaxResultBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.MaxMediaBytes);

        var options = new ToolCatalogOptions { MaxResultBytes = Options.MaxResultBytes, MaxMediaBytes = Options.MaxMediaBytes };
        return new ToolCatalog([.. _tools], new ToolPipeline(Policy, AuditSink, options, TimeProvider));
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(_[a-z0-9]+)+$")]
    private static partial Regex ToolName();
}
