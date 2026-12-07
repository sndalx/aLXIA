using aLX.IA.Audit;

namespace aLX.IA.Database.Tests;

/// <summary>What can be checked without a database server.</summary>
public sealed class DatabaseSkillTests
{
    // Nothing listens on port 1: the connection fails at once.
    private const string Unreachable = "Host=127.0.0.1;Port=1;Database=gmao;Username=lector;Password=SECRETO-NO-SALE";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DatabaseSkill CreateSkill() => new(Options());

    private static DatabaseSkillOptions Options()
    {
        var options = new DatabaseSkillOptions { ConnectTimeout = TimeSpan.FromSeconds(2) };
        options.Targets["vps"] = new DatabaseTarget { ConnectionString = Unreachable, Description = "Base de pruebas" };
        return options;
    }

    [Fact]
    public void A_skill_needs_a_target_and_never_shows_a_bad_connection_string()
    {
        Assert.Throws<ArgumentException>(() => new DatabaseSkill(new DatabaseSkillOptions()));

        var options = new DatabaseSkillOptions();
        options.Targets["mal"] = new DatabaseTarget { ConnectionString = "Hosst=x;Password=SECRETO-NO-SALE" };
        var exception = Assert.Throws<ArgumentException>(() => new DatabaseSkill(options));
        Assert.Contains("mal", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETO", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_password_secret_is_asked_when_connecting_and_cannot_go_with_a_password_in_the_string()
    {
        var both = new DatabaseSkillOptions();
        both.Targets["vps"] = new DatabaseTarget { ConnectionString = Unreachable, PasswordSecret = "pg-vps/password" };
        Assert.Throws<ArgumentException>(() => new DatabaseSkill(both));

        var options = new DatabaseSkillOptions { ConnectTimeout = TimeSpan.FromSeconds(2), Secrets = new NoSecrets() };
        options.Targets["vps"] = new DatabaseTarget
        {
            ConnectionString = "Host=127.0.0.1;Port=1;Database=gmao;Username=lector",
            PasswordSecret = "pg-vps/password",
        };
        await using var skill = new DatabaseSkill(options);

        var exception = await Assert.ThrowsAsync<ToolException>(() => skill.QueryAsync("vps", "SELECT 1", cancellationToken: Ct));
        Assert.Contains(exception.Code, new[] { "secret_missing", "connection_failed" });
    }

    private sealed class NoSecrets : aLX.IA.Secrets.ISecretResolver
    {
        public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default) => ValueTask.FromResult<string?>(null);
    }

    [Fact]
    public void Targets_are_listed_by_alias_without_connection_details()
    {
        using var skill = CreateSkill();

        var target = Assert.Single(skill.ListTargets().Targets);

        Assert.Equal(new DatabaseTargetInfo("vps", "Base de pruebas"), target);
    }

    [Fact]
    public async Task An_unknown_target_or_an_empty_query_is_an_error_for_the_model()
    {
        await using var skill = CreateSkill();

        var unknown = await Assert.ThrowsAsync<ToolException>(() => skill.QueryAsync("produccion", "SELECT 1", cancellationToken: Ct));
        Assert.Equal("unknown_target", unknown.Code);
        Assert.Contains("vps", unknown.Message, StringComparison.Ordinal);

        var empty = await Assert.ThrowsAsync<ToolException>(() => skill.QueryAsync("vps", " ; ", cancellationToken: Ct));
        Assert.Equal("invalid_argument", empty.Code);

        var noTable = await Assert.ThrowsAsync<ToolException>(() => skill.DescribeTableAsync("vps", " ", cancellationToken: Ct));
        Assert.Equal("invalid_argument", noTable.Code);
    }

    [Fact]
    public async Task A_connection_failure_does_not_reveal_the_host_or_the_password()
    {
        await using var skill = CreateSkill();

        var exception = await Assert.ThrowsAsync<ToolException>(() => skill.QueryAsync("vps", "SELECT 1", cancellationToken: Ct));

        Assert.Equal("connection_failed", exception.Code);
        Assert.DoesNotContain("SECRETO", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_catalog_publishes_four_read_tools()
    {
        using var skill = CreateSkill();

        var catalog = new ToolCatalogBuilder { AuditSink = new NullSink() }.AddSkill(skill).Build();

        Assert.Equal(
            ["db_describe_table", "db_list_tables", "db_list_targets", "db_query"],
            catalog.Tools.Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(catalog.Tools, t => Assert.Equal(ToolEffect.Read, t.Effect));
    }

    private sealed class NullSink : IAuditSink
    {
        public ValueTask WriteAsync(AuditRecord record, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
