using Microsoft.Extensions.Configuration;

namespace aLX.IA.Secrets;

/// <summary>
/// Secrets from <see cref="IConfiguration"/>, so any configuration provider can be the store: a
/// JSON file decrypted by sops, Azure Key Vault, user secrets. The name's <c>/</c> becomes the
/// section separator: <c>vps-prod/password</c> is <c>vps-prod:password</c> under the root.
/// </summary>
public sealed class ConfigurationSecretResolver(IConfiguration configuration) : ISecretResolver
{
    public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var value = configuration[name.Trim().Replace('/', ':')];
        return ValueTask.FromResult(string.IsNullOrEmpty(value) ? null : value);
    }
}
