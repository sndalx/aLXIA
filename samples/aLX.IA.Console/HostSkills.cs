using aLX.IA.Database;
using aLX.IA.Files;
using aLX.IA.Http;
using aLX.IA.Secrets;
using aLX.IA.Ssh;
using Microsoft.Extensions.Configuration;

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
        var secrets = CreateSecretResolver(settings);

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

        // Databases: the password (or the whole connection string) is a secret, never in a file.
        var database = new DatabaseSkillOptions { Secrets = secrets };
        foreach (var (alias, target) in settings.Database.Targets)
        {
            var connectionStringSecret = target.ConnectionStringSecret ?? target.ConnectionStringVariable;
            string? connectionString;
            if (!string.IsNullOrEmpty(connectionStringSecret))
            {
                // The data source is built once, so a whole connection string is resolved now.
                connectionString = secrets.GetSecretAsync(connectionStringSecret).AsTask().GetAwaiter().GetResult();
                if (connectionString is null)
                {
                    warnings.WriteLine($"La base de datos '{alias}' no se usa: falta el secreto {connectionStringSecret}.");
                    continue;
                }
            }
            else if (!string.IsNullOrEmpty(target.ConnectionString))
            {
                connectionString = target.ConnectionString;
                WarnIfMissing(secrets, warnings, $"La base de datos '{alias}'", target.PasswordSecret);
            }
            else
            {
                warnings.WriteLine($"La base de datos '{alias}' no se usa: no tiene ConnectionString ni ConnectionStringSecret.");
                continue;
            }

            database.Targets[alias] = new DatabaseTarget
            {
                ConnectionString = connectionString,
                PasswordSecret = string.IsNullOrEmpty(connectionStringSecret) ? target.PasswordSecret : null,
                Description = target.Description,
            };
        }

        // HTTP APIs: header values (tokens) are secrets too, asked on every call.
        var http = new HttpSkillOptions { Secrets = secrets };
        foreach (var (alias, target) in settings.Http.Targets)
        {
            var api = new HttpTarget { BaseAddress = new Uri(target.BaseAddress), Description = target.Description };
            foreach (var (header, secret) in target.HeaderVariables.Concat(target.HeaderSecrets))
            {
                api.HeaderSecrets[header] = secret;
            }

            WarnIfMissing(secrets, warnings, $"La API '{alias}'", [.. api.HeaderSecrets.Values]);
            http.Targets[alias] = api;
        }

        // SSH: a closed catalog of commands; passwords and passphrases are secrets.
        var ssh = new SshSkillOptions { Secrets = secrets };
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
            var passwordSecret = target.PasswordSecret ?? target.PasswordVariable;
            if (string.IsNullOrEmpty(target.PrivateKeyPath) && passwordSecret is null)
            {
                warnings.WriteLine($"El servidor '{alias}' no se usa: no tiene clave privada ni PasswordSecret.");
                continue;
            }

            WarnIfMissing(secrets, warnings, $"El servidor '{alias}'", passwordSecret, target.PassphraseSecret ?? target.PassphraseVariable);

            var server = new SshTarget
            {
                Host = target.Host,
                Port = target.Port,
                Username = target.Username,
                PrivateKeyPath = target.PrivateKeyPath is { } key ? Environment.ExpandEnvironmentVariables(key) : null,
                PassphraseSecret = target.PassphraseSecret ?? target.PassphraseVariable,
                PasswordSecret = passwordSecret,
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

    /// <summary>
    /// The secret file given in the settings, if any, and then the environment variables
    /// (ADR-0011). The file is read once and is never written.
    /// </summary>
    private static ISecretResolver CreateSecretResolver(ConsoleSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.SecretsFile))
        {
            return EnvironmentSecretResolver.Default;
        }

        // Read as a stream: sops exec-file hands over a named pipe, which can only be read once.
        var path = Environment.ExpandEnvironmentVariables(settings.SecretsFile);
        using var stream = File.OpenRead(path);
        var file = new ConfigurationBuilder().AddJsonStream(stream).Build();
        return new ChainedSecretResolver(new ConfigurationSecretResolver(file), EnvironmentSecretResolver.Default);
    }

    /// <summary>A missing secret makes the calls of that target fail; say so at start-up.</summary>
    private static void WarnIfMissing(ISecretResolver secrets, TextWriter warnings, string subject, params string?[] names)
    {
        foreach (var name in names)
        {
            if (!string.IsNullOrEmpty(name) && secrets.GetSecretAsync(name).AsTask().GetAwaiter().GetResult() is null)
            {
                warnings.WriteLine($"{subject} fallará hasta que exista el secreto {name}.");
            }
        }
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
