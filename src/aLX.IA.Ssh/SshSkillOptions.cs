using aLX.IA.Secrets;

namespace aLX.IA.Ssh;

/// <summary>
/// A command the model may run, from a closed catalog. The model never writes a command line: it
/// picks a command by name and gives values for its parameters, which must match their pattern and
/// go to the shell quoted.
/// </summary>
public sealed class SshCommandDefinition
{
    /// <summary>
    /// The command line, with a placeholder <c>{name}</c> for each parameter, such as
    /// <c>journalctl -u {servicio} -n {lineas} --no-pager</c>.
    /// </summary>
    public required string CommandLine { get; set; }

    /// <summary>What the command shows, for the model.</summary>
    public required string Description { get; set; }

    public Dictionary<string, SshParameter> Parameters { get; } = new(StringComparer.Ordinal);
}

public sealed class SshParameter
{
    /// <summary>
    /// Regular expression the whole value must match, such as <c>[a-z0-9@._-]{1,64}</c>. Keep it
    /// as narrow as the command allows: it is the main control on what reaches the shell.
    /// </summary>
    public required string Pattern { get; set; }

    public string? Description { get; set; }
}

/// <summary>A server the model may run catalog commands on, known to it only by its alias.</summary>
public sealed class SshTarget
{
    public required string Host { get; set; }

    public int Port { get; set; } = 22;

    /// <summary>A user that can only read what the catalog commands need (ADR-0003).</summary>
    public required string Username { get; set; }

    /// <summary>Path of the private key. Preferred over a password.</summary>
    public string? PrivateKeyPath { get; set; }

    public string? PrivateKeyPassphrase { get; set; }

    /// <summary>Name of the secret with the passphrase of the key, instead of <see cref="PrivateKeyPassphrase"/>.</summary>
    public string? PassphraseSecret { get; set; }

    public string? Password { get; set; }

    /// <summary>
    /// Name of the secret with the password, such as <c>vps-prod/password</c>, instead of
    /// <see cref="Password"/>. Asked of <see cref="SshSkillOptions.Secrets"/> on every call.
    /// </summary>
    public string? PasswordSecret { get; set; }

    /// <summary>
    /// SHA-256 fingerprint of the server host key, as <c>ssh-keygen -lf</c> prints it
    /// (<c>SHA256:…</c>). Required: a server whose key does not match is never trusted.
    /// </summary>
    public required string HostKeySha256 { get; set; }

    /// <summary>What the server is, shown to the model by <c>ssh_list_targets</c>.</summary>
    public string? Description { get; set; }

    /// <summary>Names of the catalog commands allowed on this server.</summary>
    public List<string> Commands { get; } = [];
}

public sealed class SshSkillOptions
{
    /// <summary>The allowed servers, by alias.</summary>
    public Dictionary<string, SshTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where the secrets named by the targets are kept. Environment variables by default.</summary>
    public ISecretResolver Secrets { get; set; } = EnvironmentSecretResolver.Default;

    /// <summary>The command catalog, by name. Each target says which of them it allows.</summary>
    public Dictionary<string, SshCommandDefinition> Commands { get; } = new(StringComparer.Ordinal);

    /// <summary>Longest to wait for the connection.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Longest a command may run before it is canceled.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Most bytes returned of the standard output, and again of the error output.</summary>
    public int MaxOutputBytes { get; set; } = 32 * 1024;
}
