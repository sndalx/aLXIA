namespace aLX.IA.Secrets;

/// <summary>
/// Gives a secret (a password, a token, a connection string) by name, such as
/// <c>vps-prod/password</c>. Skills ask for secrets by name and never know where they are kept:
/// the host picks the store (environment variables, an encrypted file, a vault). See ADR-0011.
/// </summary>
/// <remarks>
/// A name is configuration, not a secret, and may appear in logs. A value never does: not in the
/// audit, not in errors and never in what the model sees.
/// </remarks>
public interface ISecretResolver
{
    /// <summary>The value of the secret, or <c>null</c> when this store does not have it.</summary>
    ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default);
}

/// <summary>Helpers for skills that resolve secrets.</summary>
public static class SecretResolverExtensions
{
    /// <summary>
    /// The value of a secret a target needs. When it is missing the call fails with
    /// <c>secret_missing</c>, which names the target but not the secret.
    /// </summary>
    public static async ValueTask<string> GetRequiredSecretAsync(
        this ISecretResolver resolver,
        string name,
        string target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        var value = await resolver.GetSecretAsync(name, cancellationToken).ConfigureAwait(false);
        return string.IsNullOrEmpty(value)
            ? throw new ToolException("secret_missing", $"A credential of target '{target}' is not available. The administrator has to configure it.")
            : value;
    }
}
