using aLX.IA.Secrets;

namespace aLX.IA.Http;

/// <summary>An HTTP API the model may read, known to it only by its alias.</summary>
public sealed class HttpTarget
{
    /// <summary>
    /// Base address, such as <c>https://api.ejemplo.com/v1/</c>. Every request stays under it: same
    /// scheme, host and port, and a path that starts with its path. The model never sees it.
    /// </summary>
    public required Uri BaseAddress { get; set; }

    /// <summary>What the API offers, shown to the model by <c>http_list_targets</c>.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Headers sent with every request, such as <c>Authorization</c>. The host resolves their
    /// values; the model, the audit log and the results never see them.
    /// </summary>
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Headers whose value is a secret, by header name: <c>Authorization</c> to <c>gmao/token</c>.
    /// Asked of <see cref="HttpSkillOptions.Secrets"/> on every call; never seen by the model.
    /// </summary>
    public Dictionary<string, string> HeaderSecrets { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class HttpSkillOptions
{
    /// <summary>The allowed APIs, by alias. Any other host does not exist for the model.</summary>
    public Dictionary<string, HttpTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where the secrets named by the targets are kept. Environment variables by default.</summary>
    public ISecretResolver Secrets { get; set; } = EnvironmentSecretResolver.Default;

    /// <summary>Longest a request may take, redirects included.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Most redirects followed, and only while they stay under the base address.</summary>
    public int MaxRedirects { get; set; } = 3;

    /// <summary>Most bytes read from a response; the rest is not downloaded.</summary>
    public int MaxResponseBytes { get; set; } = 1024 * 1024;

    /// <summary>Most bytes of body text returned to the model.</summary>
    public int MaxTextBytes { get; set; } = 32 * 1024;
}
