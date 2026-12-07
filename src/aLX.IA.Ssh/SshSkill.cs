using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Renci.SshNet;
using Renci.SshNet.Common;
using aLX.IA.Secrets;

namespace aLX.IA.Ssh;

public sealed record SshParameterInfo(string Name, string Pattern, string? Description);

public sealed record SshCommandInfo(string Name, string Description, string CommandLine, IReadOnlyList<SshParameterInfo> Parameters);

public sealed record SshTargetInfo(string Target, string? Description, IReadOnlyList<SshCommandInfo> Commands);

public sealed record SshTargetList(IReadOnlyList<SshTargetInfo> Targets) : IBoundedResult
{
    public bool Truncated => false;

    public int? ItemCount => Targets.Count;
}

/// <param name="ExitStatus">Exit code of the command. A non-zero code is a result too: read <paramref name="Error"/>.</param>
/// <param name="Truncated">True when an output was longer than what is returned.</param>
public sealed record SshResult(
    string Target,
    string Command,
    int? ExitStatus,
    string Output,
    string Error,
    bool Truncated,
    double DurationMs) : IBoundedResult
{
    public int? ItemCount => null;
}

/// <summary>
/// Runs commands of a closed catalog on allowed servers, over SSH, with a fixed host key. The model
/// picks a command and gives parameter values; it never writes a command line (ADR-0003).
/// </summary>
public sealed class SshSkill
{
    private readonly SshSkillOptions _options;

    public SshSkill(SshSkillOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Targets.Count == 0)
        {
            throw new ArgumentException("At least one SSH target is required.", nameof(options));
        }

        foreach (var (name, command) in options.Commands)
        {
            var placeholders = SshCommandLine.Placeholders(command.CommandLine);
            if (!placeholders.SetEquals(command.Parameters.Keys))
            {
                throw new ArgumentException(
                    $"The placeholders of SSH command '{name}' ({string.Join(", ", placeholders)}) and its parameters ({string.Join(", ", command.Parameters.Keys)}) do not match.",
                    nameof(options));
            }

            foreach (var (parameter, definition) in command.Parameters)
            {
                try
                {
                    _ = SshCommandLine.Matches(definition.Pattern, "");
                }
                catch (ArgumentException)
                {
                    throw new ArgumentException($"The pattern of parameter '{parameter}' of SSH command '{name}' is not a valid regular expression.", nameof(options));
                }
            }
        }

        foreach (var (alias, target) in options.Targets)
        {
            if (string.IsNullOrWhiteSpace(target.HostKeySha256))
            {
                throw new ArgumentException($"SSH target '{alias}' needs the fingerprint of its host key.", nameof(options));
            }

            if (string.IsNullOrEmpty(target.PrivateKeyPath) && string.IsNullOrEmpty(target.Password) && string.IsNullOrEmpty(target.PasswordSecret))
            {
                throw new ArgumentException($"SSH target '{alias}' needs a private key or a password.", nameof(options));
            }

            if (target.Commands.FirstOrDefault(c => !options.Commands.ContainsKey(c)) is { } unknown)
            {
                throw new ArgumentException($"SSH target '{alias}' allows command '{unknown}', which is not in the catalog.", nameof(options));
            }
        }

        _options = options;
    }

    [Tool("ssh_list_targets", ToolEffect.Read)]
    [Description("Lista los servidores disponibles por SSH y, de cada uno, los comandos que se pueden ejecutar, con sus parámetros y el patrón que debe cumplir cada valor. Úsala antes de ssh_run.")]
    public SshTargetList ListTargets() =>
        new([.. _options.Targets
            .OrderBy(target => target.Key, StringComparer.OrdinalIgnoreCase)
            .Select(target => new SshTargetInfo(
                target.Key,
                target.Value.Description,
                [.. target.Value.Commands.Order(StringComparer.Ordinal).Select(name =>
                {
                    var command = _options.Commands[name];
                    return new SshCommandInfo(
                        name,
                        command.Description,
                        command.CommandLine,
                        [.. command.Parameters.Select(p => new SshParameterInfo(p.Key, p.Value.Pattern, p.Value.Description))]);
                })]))]);

    [Tool("ssh_run", ToolEffect.Read)]
    [Description("Ejecuta en un servidor uno de sus comandos del catálogo (ver ssh_list_targets) y devuelve la salida, la salida de error y el código de salida. No admite comandos libres.")]
    public async Task<SshResult> RunAsync(
        [Description("Alias del servidor.")] string target,
        [Description("Nombre del comando del catálogo.")] string command,
        [Description("Valores de los parámetros del comando, por nombre. Vacío si no tiene.")] Dictionary<string, JsonElement>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var (alias, server) = GetTarget(target);
        var name = command?.Trim() ?? "";
        if (!server.Commands.Contains(name, StringComparer.Ordinal) || !_options.Commands.TryGetValue(name, out var definition))
        {
            throw new ToolException(
                "unknown_command",
                $"Server '{alias}' has no command '{command}'. Commands: {string.Join(", ", server.Commands.Order(StringComparer.Ordinal))}.");
        }

        var values = (arguments ?? []).ToDictionary(a => a.Key, a => AsText(a.Key, a.Value), StringComparer.Ordinal);
        var commandLine = SshCommandLine.Render(name, definition, values);

        var credentials = await ResolveCredentialsAsync(alias, server, cancellationToken).ConfigureAwait(false);

        var started = Stopwatch.GetTimestamp();
        var hostKeyRejected = false;
        try
        {
            using var client = new SshClient(CreateConnectionInfo(alias, server, credentials));
            client.HostKeyReceived += (_, e) =>
            {
                e.CanTrust = SameFingerprint(e.FingerPrintSHA256, server.HostKeySha256);
                hostKeyRejected = !e.CanTrust;
            };

            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.CommandTimeout);
            using var ssh = client.CreateCommand(commandLine, Encoding.UTF8);
            try
            {
                await ssh.ExecuteAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ToolException("timeout", $"The command ran longer than {_options.CommandTimeout.TotalSeconds:0} s and was canceled.");
            }

            var (output, outputCut) = Cut(ssh.Result);
            var (error, errorCut) = Cut(ssh.Error);
            return new SshResult(
                alias,
                name,
                ssh.ExitStatus,
                output,
                error,
                outputCut || errorCut,
                Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1));
        }
        catch (SshAuthenticationException)
        {
            throw new ToolException("auth_failed", $"The server of target '{alias}' rejected the credentials.");
        }
        catch (Exception ex) when (ex is SshException or SocketException or IOException or ProxyException)
        {
            // The message of a connection error names the host: the model only knows the alias.
            throw hostKeyRejected
                ? new ToolException("host_key_mismatch", $"The host key of target '{alias}' does not match the configured fingerprint. Nothing was run.")
                : new ToolException("connection_failed", $"Could not connect to the server of target '{alias}'.");
        }
    }

    /// <summary>The password and passphrase of a call: the literal values, or their secrets resolved now.</summary>
    private async Task<(string? Password, string? Passphrase)> ResolveCredentialsAsync(string alias, SshTarget server, CancellationToken cancellationToken)
    {
        var password = server.PasswordSecret is { } passwordSecret
            ? await _options.Secrets.GetRequiredSecretAsync(passwordSecret, alias, cancellationToken).ConfigureAwait(false)
            : server.Password;
        var passphrase = server.PassphraseSecret is { } passphraseSecret
            ? await _options.Secrets.GetRequiredSecretAsync(passphraseSecret, alias, cancellationToken).ConfigureAwait(false)
            : server.PrivateKeyPassphrase;
        return (password, passphrase);
    }

    private ConnectionInfo CreateConnectionInfo(string alias, SshTarget server, (string? Password, string? Passphrase) credentials)
    {
        var methods = new List<AuthenticationMethod>();
        if (!string.IsNullOrEmpty(server.PrivateKeyPath))
        {
            try
            {
                var key = string.IsNullOrEmpty(credentials.Passphrase)
                    ? new PrivateKeyFile(server.PrivateKeyPath)
                    : new PrivateKeyFile(server.PrivateKeyPath, credentials.Passphrase);
                methods.Add(new PrivateKeyAuthenticationMethod(server.Username, key));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SshException or ArgumentException or InvalidOperationException)
            {
                throw new ToolException("connection_failed", $"The private key of target '{alias}' could not be loaded.");
            }
        }

        if (credentials.Password is { Length: > 0 } password)
        {
            methods.Add(new PasswordAuthenticationMethod(server.Username, password));

            // Some servers only offer keyboard-interactive. Answer its hidden prompts (the password)
            // and nothing else: an echoed prompt, such as a one-time code, gets an empty answer.
            var interactive = new KeyboardInteractiveAuthenticationMethod(server.Username);
            interactive.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                {
                    prompt.Response = prompt.IsEchoed ? "" : password;
                }
            };
            methods.Add(interactive);
        }

        return new ConnectionInfo(server.Host, server.Port, server.Username, [.. methods]) { Timeout = _options.ConnectTimeout };
    }

    /// <summary>Compares fingerprints in constant time, with or without the <c>SHA256:</c> prefix and padding.</summary>
    internal static bool SameFingerprint(string received, string expected)
    {
        static string Normalize(string value)
        {
            var trimmed = value.Trim();
            if (trimmed.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[7..];
            }

            return trimmed.TrimEnd('=');
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Normalize(received)),
            Encoding.ASCII.GetBytes(Normalize(expected)));
    }

    private static string AsText(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        _ => throw new ToolException("invalid_argument", $"The value of '{name}' must be a string or a number."),
    };

    private (string Text, bool Cut) Cut(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= _options.MaxOutputBytes)
        {
            return (text, false);
        }

        // Keep the end: the last lines of a log or an output are usually what matters.
        var keep = text.Length;
        while (keep > 0 && Encoding.UTF8.GetByteCount(text.AsSpan(text.Length - keep)) > _options.MaxOutputBytes)
        {
            keep -= Math.Max(1, keep / 16);
        }

        var start = text.Length - keep;
        if (start < text.Length && char.IsLowSurrogate(text[start]))
        {
            start++;
        }

        return ("…" + text[start..], true);
    }

    private (string Alias, SshTarget Target) GetTarget(string target) =>
        target is not null && _options.Targets.TryGetValue(target.Trim(), out var server)
            ? (target.Trim(), server)
            : throw new ToolException(
                "unknown_target",
                $"There is no SSH target '{target}'. Available: {string.Join(", ", _options.Targets.Keys.Order(StringComparer.OrdinalIgnoreCase))}.");
}
