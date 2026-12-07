using System.Text.Json;

namespace aLX.IA.Ssh.Tests;

/// <summary>
/// Against a real server, such as the test VPS. They run only when these environment variables are
/// set: <c>ALXIA_TEST_SSH_HOST</c>, <c>ALXIA_TEST_SSH_USER</c>, <c>ALXIA_TEST_SSH_KEY</c> (path of
/// the private key) or <c>ALXIA_TEST_SSH_PASSWORD</c>, and <c>ALXIA_TEST_SSH_HOSTKEY</c> (<c>SHA256:…</c>, from <c>ssh-keygen -lf</c>);
/// optionally <c>ALXIA_TEST_SSH_PORT</c>. The commands only read.
/// </summary>
public sealed class SshIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_catalog_command_runs_and_its_argument_stays_one_literal_argument()
    {
        var skill = new SshSkill(Options() ?? Skip());

        var uptime = await skill.RunAsync("vps", "uptime", cancellationToken: Ct);
        Assert.Equal(0, uptime.ExitStatus);
        Assert.Contains("load average", uptime.Output, StringComparison.Ordinal);

        var echo = await skill.RunAsync(
            "vps",
            "eco",
            new Dictionary<string, JsonElement> { ["texto"] = JsonSerializer.SerializeToElement("hola $(id) `id` ; id") },
            Ct);
        Assert.Equal("hola $(id) `id` ; id\n", echo.Output);
    }

    [Fact]
    public async Task A_wrong_host_key_is_never_trusted()
    {
        var options = Options() ?? Skip();
        options.Targets["vps"].HostKeySha256 = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        var exception = await Assert.ThrowsAsync<ToolException>(() => new SshSkill(options).RunAsync("vps", "uptime", cancellationToken: Ct));

        Assert.Equal("host_key_mismatch", exception.Code);
    }

    [Fact]
    public async Task A_command_longer_than_the_timeout_is_canceled()
    {
        var options = Options() ?? Skip();
        options.CommandTimeout = TimeSpan.FromSeconds(1);

        var exception = await Assert.ThrowsAsync<ToolException>(() => new SshSkill(options).RunAsync("vps", "espera", cancellationToken: Ct));

        Assert.Equal("timeout", exception.Code);
    }

    private static SshSkillOptions? Options()
    {
        var host = Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_HOST");
        var user = Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_USER");
        var key = Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_KEY");
        var password = Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_PASSWORD");
        var hostKey = Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_HOSTKEY");
        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(user) || (string.IsNullOrEmpty(key) && string.IsNullOrEmpty(password)) || string.IsNullOrEmpty(hostKey))
        {
            return null;
        }

        var options = new SshSkillOptions();
        options.Commands["uptime"] = new SshCommandDefinition { CommandLine = "uptime", Description = "Carga" };
        var echo = new SshCommandDefinition { CommandLine = "printf '%s\\n' {texto}", Description = "Eco" };
        echo.Parameters["texto"] = new SshParameter { Pattern = ".{1,100}" };
        options.Commands["eco"] = echo;
        options.Commands["espera"] = new SshCommandDefinition { CommandLine = "sleep 10", Description = "Espera" };

        var server = new SshTarget
        {
            Host = host,
            Port = int.TryParse(Environment.GetEnvironmentVariable("ALXIA_TEST_SSH_PORT"), out var port) ? port : 22,
            Username = user,
            PrivateKeyPath = string.IsNullOrEmpty(key) ? null : key,
            Password = string.IsNullOrEmpty(password) ? null : password,
            HostKeySha256 = hostKey,
        };
        server.Commands.AddRange(["uptime", "eco", "espera"]);
        options.Targets["vps"] = server;
        return options;
    }

    private static SshSkillOptions Skip()
    {
        Assert.Skip("Set ALXIA_TEST_SSH_HOST, _USER, _KEY (or _PASSWORD) and _HOSTKEY to run the SSH integration tests.");
        return null!;
    }
}
