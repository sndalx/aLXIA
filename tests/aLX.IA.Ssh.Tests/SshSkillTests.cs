using System.Text.Json;
using aLX.IA.Audit;

namespace aLX.IA.Ssh.Tests;

/// <summary>What can be checked without an SSH server.</summary>
public sealed class SshSkillTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SshSkillOptions Options()
    {
        var options = new SshSkillOptions { ConnectTimeout = TimeSpan.FromSeconds(2) };
        options.Commands["disco"] = new SshCommandDefinition { CommandLine = "df -h", Description = "Espacio en disco" };
        var logs = new SshCommandDefinition { CommandLine = "journalctl -u {servicio} -n {lineas} --no-pager", Description = "Últimas líneas del log de un servicio" };
        logs.Parameters["servicio"] = new SshParameter { Pattern = "[a-z0-9@._-]{1,64}", Description = "Unidad de systemd" };
        logs.Parameters["lineas"] = new SshParameter { Pattern = "[0-9]{1,4}" };
        options.Commands["logs"] = logs;

        // Nothing listens on port 1: the connection fails at once.
        var server = new SshTarget
        {
            Host = "127.0.0.1",
            Port = 1,
            Username = "lector",
            Password = "SECRETO-NO-SALE",
            HostKeySha256 = "SHA256:abc",
            Description = "VPS de pruebas",
        };
        server.Commands.AddRange(["disco", "logs"]);
        options.Targets["vps"] = server;
        return options;
    }

    [Fact]
    public void Values_are_checked_against_their_pattern_and_quoted_for_the_shell()
    {
        var logs = Options().Commands["logs"];

        Assert.Equal(
            "journalctl -u 'nginx.service' -n '50' --no-pager",
            SshCommandLine.Render("logs", logs, new Dictionary<string, string> { ["servicio"] = "nginx.service", ["lineas"] = "50" }));

        var injection = Assert.Throws<ToolException>(() =>
            SshCommandLine.Render("logs", logs, new Dictionary<string, string> { ["servicio"] = "nginx; rm -rf /", ["lineas"] = "50" }));
        Assert.Equal("invalid_argument", injection.Code);

        var missing = Assert.Throws<ToolException>(() =>
            SshCommandLine.Render("logs", logs, new Dictionary<string, string> { ["servicio"] = "nginx" }));
        Assert.Contains("lineas", missing.Message, StringComparison.Ordinal);

        var extra = Assert.Throws<ToolException>(() =>
            SshCommandLine.Render("logs", logs, new Dictionary<string, string> { ["servicio"] = "nginx", ["lineas"] = "5", ["sudo"] = "si" }));
        Assert.Contains("sudo", extra.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_quote_inside_a_value_stays_inside_the_argument()
    {
        Assert.Equal("'it'\\''s; ls'", SshCommandLine.Quote("it's; ls"));
    }

    [Fact]
    public void The_configuration_is_checked_when_the_skill_is_built()
    {
        var placeholders = Options();
        placeholders.Commands["disco"].CommandLine = "df -h {ruta}";
        Assert.Contains("ruta", Assert.Throws<ArgumentException>(() => new SshSkill(placeholders)).Message, StringComparison.Ordinal);

        var unknown = Options();
        unknown.Targets["vps"].Commands.Add("reiniciar");
        Assert.Contains("reiniciar", Assert.Throws<ArgumentException>(() => new SshSkill(unknown)).Message, StringComparison.Ordinal);

        var noHostKey = Options();
        noHostKey.Targets["vps"].HostKeySha256 = " ";
        Assert.Throws<ArgumentException>(() => new SshSkill(noHostKey));

        var noCredentials = Options();
        noCredentials.Targets["vps"].Password = null;
        Assert.Throws<ArgumentException>(() => new SshSkill(noCredentials));

        var badPattern = Options();
        badPattern.Commands["logs"].Parameters["lineas"].Pattern = "[0-9";
        Assert.Throws<ArgumentException>(() => new SshSkill(badPattern));
    }

    [Fact]
    public void Targets_are_listed_with_their_commands_but_not_their_host()
    {
        var list = new SshSkill(Options()).ListTargets();

        var server = Assert.Single(list.Targets);
        Assert.Equal(["disco", "logs"], server.Commands.Select(c => c.Name));
        Assert.Equal(["servicio", "lineas"], server.Commands[1].Parameters.Select(p => p.Name));
        Assert.DoesNotContain("127.0.0.1", JsonSerializer.Serialize(list), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_catalog_commands_run_and_a_failed_connection_reveals_nothing()
    {
        var skill = new SshSkill(Options());

        var free = await Assert.ThrowsAsync<ToolException>(() => skill.RunAsync("vps", "cat /etc/shadow", cancellationToken: Ct));
        Assert.Equal("unknown_command", free.Code);

        // A number is accepted for a parameter; the call gets as far as connecting.
        var arguments = new Dictionary<string, JsonElement>
        {
            ["servicio"] = JsonSerializer.SerializeToElement("nginx"),
            ["lineas"] = JsonSerializer.SerializeToElement(50),
        };
        var failed = await Assert.ThrowsAsync<ToolException>(() => skill.RunAsync("vps", "logs", arguments, Ct));
        Assert.Equal("connection_failed", failed.Code);
        Assert.DoesNotContain("127.0.0.1", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETO", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_can_be_a_secret_that_is_asked_on_each_call()
    {
        var options = Options();
        var server = options.Targets["vps"];
        server.Password = null;
        server.PasswordSecret = "vps-prod/password";
        options.Secrets = new NoSecrets();
        var skill = new SshSkill(options);

        var exception = await Assert.ThrowsAsync<ToolException>(() => skill.RunAsync("vps", "disco", cancellationToken: Ct));

        Assert.Equal("secret_missing", exception.Code);
        Assert.DoesNotContain("password", exception.Message, StringComparison.Ordinal);
    }

    private sealed class NoSecrets : aLX.IA.Secrets.ISecretResolver
    {
        public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);
    }

    [Fact]
    public void Fingerprints_compare_with_or_without_prefix_and_padding()
    {
        Assert.True(SshSkill.SameFingerprint("nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8", "SHA256:nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8="));
        Assert.False(SshSkill.SameFingerprint("nThbg6kXUpJWGl7E1IGOCspRomTxdCARLviKw6E5SY8", "SHA256:otraHuella"));
    }

    [Fact]
    public void The_catalog_publishes_two_read_tools()
    {
        var catalog = new ToolCatalogBuilder { AuditSink = new NullSink() }.AddSkill(new SshSkill(Options())).Build();

        Assert.Equal(["ssh_list_targets", "ssh_run"], catalog.Tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(catalog.Tools, t => Assert.Equal(ToolEffect.Read, t.Effect));
    }

    private sealed class NullSink : IAuditSink
    {
        public ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
