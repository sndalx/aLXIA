namespace aLX.IA.ConsoleHost;

public sealed class ConsoleSettings
{
    /// <summary><c>ollama</c> or <c>anthropic</c>. Always an explicit choice (ADR-0003).</summary>
    public string Provider { get; set; } = "ollama";

    public float? Temperature { get; set; }

    public OllamaSettings Ollama { get; set; } = new();

    public AnthropicSettings Anthropic { get; set; } = new();

    public string AuditPath { get; set; } = "%LOCALAPPDATA%/aLXIA/audit.jsonl";

    /// <summary>
    /// JSON file with secrets by name (<c>{ "vps-prod": { "password": "…" } }</c>), asked before the
    /// environment variables. Meant for a file decrypted on the fly, such as
    /// <c>sops exec-file secretos.enc.json 'aLX.IA.Console --SecretsFile {}'</c> (ADR-0011).
    /// </summary>
    public string? SecretsFile { get; set; }

    public FilesSettings Files { get; set; } = new();

    public DatabaseSettings Database { get; set; } = new();

    public HttpSettings Http { get; set; } = new();

    public SshSettings Ssh { get; set; } = new();
}

public sealed class OllamaSettings
{
    public string Endpoint { get; set; } = "http://127.0.0.1:11434";

    public string Model { get; set; } = "qwen4:35b-a3b";

    public int ContextLength { get; set; } = 32768;
}

public sealed class AnthropicSettings
{
    public string Model { get; set; } = "claude-sonnet-5-5";

    public int MaxOutputTokens { get; set; } = 4096;
}

public sealed class FilesSettings
{
    public Dictionary<string, FileTargetSettings> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Replaces the default ignored names (bin, obj…) for every target. Empty ignores nothing.</summary>
    public List<string>? IgnoredNames { get; set; }
}

public sealed class FileTargetSettings
{
    public string Root { get; set; } = ".";

    public string? Description { get; set; }

    /// <summary>Replaces the ignored names for this target only. Empty ignores nothing.</summary>
    public List<string>? IgnoredNames { get; set; }
}

public sealed class DatabaseSettings
{
    public Dictionary<string, DatabaseTargetSettings> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class DatabaseTargetSettings
{
    /// <summary>Connection string without the password, which comes from <see cref="PasswordSecret"/>.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Name of the secret with the password (ADR-0011), such as <c>pg-vps/password</c>.</summary>
    public string? PasswordSecret { get; set; }

    /// <summary>Name of the secret with the whole connection string, password included.</summary>
    public string? ConnectionStringSecret { get; set; }

    /// <summary>Earlier name of <see cref="ConnectionStringSecret"/>: an environment variable is a secret name too.</summary>
    public string? ConnectionStringVariable { get; set; }

    public string? Description { get; set; }
}

public sealed class HttpSettings
{
    public Dictionary<string, HttpTargetSettings> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class HttpTargetSettings
{
    public string BaseAddress { get; set; } = "";

    public string? Description { get; set; }

    /// <summary>
    /// Header name to the name of the secret with its value, such as
    /// <c>"Authorization": "gmao/token"</c>. The value itself never goes in a settings file.
    /// </summary>
    public Dictionary<string, string> HeaderSecrets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Earlier name of <see cref="HeaderSecrets"/>, with environment variable names.</summary>
    public Dictionary<string, string> HeaderVariables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SshSettings
{
    public Dictionary<string, SshTargetSettings> Targets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, SshCommandSettings> Commands { get; set; } = new(StringComparer.Ordinal);
}

public sealed class SshTargetSettings
{
    public string Host { get; set; } = "";

    public int Port { get; set; } = 22;

    public string Username { get; set; } = "";

    public string? PrivateKeyPath { get; set; }

    /// <summary>Name of the secret with the passphrase of the key, if it has one.</summary>
    public string? PassphraseSecret { get; set; }

    /// <summary>Name of the secret with the password, when there is no key, such as <c>vps-prod/password</c>.</summary>
    public string? PasswordSecret { get; set; }

    /// <summary>Earlier name of <see cref="PassphraseSecret"/>, with an environment variable name.</summary>
    public string? PassphraseVariable { get; set; }

    /// <summary>Earlier name of <see cref="PasswordSecret"/>, with an environment variable name.</summary>
    public string? PasswordVariable { get; set; }

    /// <summary><c>SHA256:…</c>, as <c>ssh-keygen -lf</c> prints it.</summary>
    public string HostKeySha256 { get; set; } = "";

    public string? Description { get; set; }

    public List<string> Commands { get; set; } = [];
}

public sealed class SshCommandSettings
{
    public string CommandLine { get; set; } = "";

    public string Description { get; set; } = "";

    public Dictionary<string, SshParameterSettings> Parameters { get; set; } = new(StringComparer.Ordinal);
}

public sealed class SshParameterSettings
{
    public string Pattern { get; set; } = "";

    public string? Description { get; set; }
}
