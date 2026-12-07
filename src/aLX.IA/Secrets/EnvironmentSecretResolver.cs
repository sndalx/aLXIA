using System.Text;

namespace aLX.IA.Secrets;

/// <summary>
/// Secrets from environment variables: the default store. The name is turned into a variable name
/// by upper-casing it and replacing anything that is not a letter or a digit with <c>_</c>, after
/// an optional prefix: <c>vps-prod/password</c> is <c>VPS_PROD_PASSWORD</c>, and an existing
/// variable name such as <c>ALXIA_VPS_PASSWORD</c> stays as it is.
/// </summary>
public sealed class EnvironmentSecretResolver(string prefix = "") : ISecretResolver
{
    public static EnvironmentSecretResolver Default { get; } = new();

    public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Environment.GetEnvironmentVariable(VariableName(name)) is { Length: > 0 } value ? value : null);

    /// <summary>The environment variable that holds a secret.</summary>
    public string VariableName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var variable = new StringBuilder(prefix.Length + name.Length).Append(prefix);
        foreach (var c in name.Trim())
        {
            variable.Append(char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
        }

        return variable.ToString();
    }
}
