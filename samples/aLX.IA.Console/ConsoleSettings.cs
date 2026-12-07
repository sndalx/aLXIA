namespace aLX.IA.ConsoleHost;

public sealed class ConsoleSettings
{
    /// <summary><c>ollama</c> or <c>anthropic</c>. Always an explicit choice (ADR-0003).</summary>
    public string Provider { get; set; } = "ollama";

    public float? Temperature { get; set; }

    public OllamaSettings Ollama { get; set; } = new();

    public AnthropicSettings Anthropic { get; set; } = new();

    public string AuditPath { get; set; } = "%LOCALAPPDATA%/aLXIA/audit.jsonl";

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
    /// <summary>
    /// Environment variable that holds the connection string. The connection string itself never
    /// goes in a settings file.
    /// </summary>
    public string ConnectionStringVariable { get; set; } = "";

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
    /// Header name to the environment variable that holds its value, such as
    /// <c>"Authorization": "ALXIA_API_TOKEN"</c>. The value itself never goes in a settings file.
    /// </summary>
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

    /// <summary>Environment variable with the passphrase of the key, if it has one.</summary>
    public string? PassphraseVariable { get; set; }

    /// <summary>Environment variable with the password, when there is no key.</summary>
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
