using aLX.IA.Database;
using aLX.IA.Files;
using aLX.IA.Http;
using aLX.IA.Ssh;

namespace aLX.IA.ConsoleHost;

/// <summary>
/// The skills a host builds from its settings. Shared by the console and the MCP server, so both
/// offer the same tools from the same configuration. Secrets come from environment variables whose
/// names are in the settings; a target whose variables are missing is left out with a warning.
/// </summary>
internal sealed class HostSkills : IAsyncDisposable
{
    private HostSkills(FilesSkillOptions files, DatabaseSkill? database, HttpSkill? http, SshSkill? ssh)
    {
        Files = files;
        Database = database;
        Http = http;
        Ssh = ssh;
    }

    public FilesSkillOptions Files { get; }

    public DatabaseSkill? Database { get; }

    public HttpSkill? Http { get; }

    public SshSkill? Ssh { get; }

    public IReadOnlyList<string> DatabaseTargets => Database?.ListTargets().Targets.Select(t => t.Target).ToList() ?? [];

    public IReadOnlyList<string> HttpTargets => Http?.ListTargets().Targets.Select(t => t.Target).ToList() ?? [];

    public IReadOnlyList<string> SshTargets => Ssh?.ListTargets().Targets.Select(t => t.Target).ToList() ?? [];

    /// <param name="warnings">Where to say which targets are left out. Standard error, so stdout stays clean for MCP.</param>
    public static HostSkills Create(ConsoleSettings settings, TextWriter warnings)
    {
        // Files.
        var files = new FilesSkillOptions();
        if (settings.Files.IgnoredNames is { } ignoredNames)
        {
            files.IgnoredNames.Clear();
            files.IgnoredNames.AddRange(ignoredNames);
        }

        foreach (var (alias, target) in settings.Files.Targets)
        {
            files.Targets[alias] = new FileTarget
            {
                Root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(target.Root)),
                Description = target.Description,
                IgnoredNames = target.IgnoredNames,
            };
        }

        // Databases: the connection string comes from an environment variable, never from a file.
        var database = new DatabaseSkillOptions();
        foreach (var (alias, target) in settings.Database.Targets)
        {
            if (Environment.GetEnvironmentVariable(target.ConnectionStringVariable) is { Length: > 0 } connectionString)
            {
                database.Targets[alias] = new DatabaseTarget { ConnectionString = connectionString, Description = target.Description };
            }
            else
            {
                warnings.WriteLine($"La base de datos '{alias}' no se usa: falta la variable de entorno {target.ConnectionStringVariable}.");
            }
        }

        // HTTP APIs: header values (tokens) come from environment variables too.
        var http = new HttpSkillOptions();
        foreach (var (alias, target) in settings.Http.Targets)
        {
            var missing = target.HeaderVariables.Values.Where(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))).ToList();
            if (missing.Count > 0)
            {
                warnings.WriteLine($"La API '{alias}' no se usa: faltan las variables de entorno {string.Join(", ", missing)}.");
                continue;
            }

            var api = new HttpTarget { BaseAddress = new Uri(target.BaseAddress), Description = target.Description };
            foreach (var (header, variable) in target.HeaderVariables)
            {
                api.Headers[header] = Environment.GetEnvironmentVariable(variable)!;
            }

            http.Targets[alias] = api;
        }

        // SSH: a closed catalog of commands; passwords and passphrases come from environment variables.
        var ssh = new SshSkillOptions();
        foreach (var (name, command) in settings.Ssh.Commands)
        {
            var definition = new SshCommandDefinition { CommandLine = command.CommandLine, Description = command.Description };
            foreach (var (parameter, value) in command.Parameters)
            {
                definition.Parameters[parameter] = new SshParameter { Pattern = value.Pattern, Description = value.Description };
            }

            ssh.Commands[name] = definition;
        }

        foreach (var (alias, target) in settings.Ssh.Targets)
        {
            var password = target.PasswordVariable is { } passwordVariable ? Environment.GetEnvironmentVariable(passwordVariable) : null;
            if (string.IsNullOrEmpty(target.PrivateKeyPath) && string.IsNullOrEmpty(password))
            {
                warnings.WriteLine($"El servidor '{alias}' no se usa: no tiene clave privada y falta la variable de entorno {target.PasswordVariable ?? "de la contraseña (PasswordVariable)"}.");
                continue;
            }

            var server = new SshTarget
            {
                Host = target.Host,
                Port = target.Port,
                Username = target.Username,
                PrivateKeyPath = target.PrivateKeyPath is { } key ? Environment.ExpandEnvironmentVariables(key) : null,
                PrivateKeyPassphrase = target.PassphraseVariable is { } passphrase ? Environment.GetEnvironmentVariable(passphrase) : null,
                Password = string.IsNullOrEmpty(password) ? null : password,
                HostKeySha256 = target.HostKeySha256,
                Description = target.Description,
            };
            server.Commands.AddRange(target.Commands);
            ssh.Targets[alias] = server;
        }

        return new HostSkills(
            files,
            database.Targets.Count > 0 ? new DatabaseSkill(database) : null,
            http.Targets.Count > 0 ? new HttpSkill(http) : null,
            ssh.Targets.Count > 0 ? new SshSkill(ssh) : null);
    }

    /// <summary>Adds every configured skill to the catalog.</summary>
    public ToolCatalogBuilder AddTo(ToolCatalogBuilder builder)
    {
        if (Files.Targets.Count > 0)
        {
            builder.AddSkill(new FilesSkill(Files));
        }

        foreach (var skill in new object?[] { Database, Http, Ssh })
        {
            if (skill is not null)
            {
                builder.AddSkill(skill);
            }
        }

        return builder;
    }

    public async ValueTask DisposeAsync()
    {
        if (Database is not null)
        {
            await Database.DisposeAsync().ConfigureAwait(false);
        }

        Http?.Dispose();
    }
}
