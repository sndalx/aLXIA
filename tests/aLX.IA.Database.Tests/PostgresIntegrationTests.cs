namespace aLX.IA.Database.Tests;

/// <summary>
/// Against a real PostgreSQL, such as the test VPS. They run only when the environment variable
/// <c>ALXIA_TEST_PG</c> holds a connection string; the user in it should be the read-only role of
/// <c>docs/sql/rol-solo-lectura.sql</c>. They need no table of their own: they read the catalog.
/// </summary>
public sealed class PostgresIntegrationTests : IAsyncDisposable
{
    private const string Variable = "ALXIA_TEST_PG";

    private readonly DatabaseSkill? _skill;

    public PostgresIntegrationTests()
    {
        if (Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } connectionString)
        {
            var options = new DatabaseSkillOptions { StatementTimeout = TimeSpan.FromSeconds(2) };
            options.Targets["pg"] = new DatabaseTarget { ConnectionString = connectionString };
            _skill = new DatabaseSkill(options);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DatabaseSkill Skill => _skill ?? throw new InvalidOperationException();

    public ValueTask DisposeAsync() => _skill?.DisposeAsync() ?? ValueTask.CompletedTask;

    [Fact]
    public async Task A_query_returns_columns_and_rows_as_text_and_stops_at_the_limit()
    {
        SkipWithoutServer();

        var result = await Skill.QueryAsync(
            "pg",
            "SELECT g AS n, g * 1.5 AS mitad, g % 2 = 0 AS par, NULL::text AS nada FROM generate_series(1, 1000) AS g;",
            maxRows: 3,
            Ct);

        Assert.Equal(["n", "mitad", "par", "nada"], result.Columns.Select(c => c.Name));
        Assert.Equal(3, result.Rows.Count);
        Assert.Equal(["1", "1.5", "f", null], result.Rows[0]);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task Writing_is_rejected_even_through_a_function()
    {
        SkipWithoutServer();

        var insert = await Assert.ThrowsAsync<ToolException>(() => Skill.QueryAsync("pg", "INSERT INTO pg_temp.x VALUES (1)", cancellationToken: Ct));
        Assert.Equal("not_a_query", insert.Code);

        var locking = await Assert.ThrowsAsync<ToolException>(() => Skill.QueryAsync("pg", "SELECT * FROM pg_namespace FOR UPDATE", cancellationToken: Ct));
        Assert.NotEqual("connection_failed", locking.Code);

        var mode = await Skill.QueryAsync("pg", "SELECT current_setting('transaction_read_only')", cancellationToken: Ct);
        Assert.Equal("on", Assert.Single(mode.Rows)[0]);
    }

    [Fact]
    public async Task A_second_statement_cannot_escape_the_transaction()
    {
        SkipWithoutServer();

        var exception = await Assert.ThrowsAsync<ToolException>(() => Skill.QueryAsync("pg", "SELECT 1; COMMIT; SELECT 2", cancellationToken: Ct));

        Assert.Equal("multiple_statements", exception.Code);
    }

    [Fact]
    public async Task A_slow_query_is_canceled_by_the_timeout()
    {
        SkipWithoutServer();

        var exception = await Assert.ThrowsAsync<ToolException>(() => Skill.QueryAsync("pg", "SELECT pg_sleep(5)", cancellationToken: Ct));

        Assert.Equal("timeout", exception.Code);
    }

    [Fact]
    public async Task An_error_points_at_the_position_in_the_query_of_the_model()
    {
        SkipWithoutServer();

        var exception = await Assert.ThrowsAsync<ToolException>(() => Skill.QueryAsync("pg", "SELECT columna_que_no_existe FROM pg_class", cancellationToken: Ct));

        Assert.Equal("query_error", exception.Code);
        Assert.Contains("42703", exception.Message, StringComparison.Ordinal);
        Assert.Contains("at character 8", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tables_are_listed_and_described_from_the_catalog()
    {
        SkipWithoutServer();

        var tables = await Skill.ListTablesAsync("pg", "pg_catalog", Ct);
        var pgClass = Assert.Single(tables.Tables, t => t.Name == "pg_class");
        Assert.Equal("table", pgClass.Kind);
        Assert.True(pgClass.CanSelect);

        var description = await Skill.DescribeTableAsync("pg", "pg_catalog.pg_namespace", cancellationToken: Ct);
        Assert.Equal("pg_namespace", description.Name);
        Assert.Contains(description.Columns, c => c.Name == "nspname" && c.Type == "name" && !c.Nullable);
        Assert.NotEmpty(description.Indexes);

        var missing = await Assert.ThrowsAsync<ToolException>(() => Skill.DescribeTableAsync("pg", "no_existe_esta_tabla", cancellationToken: Ct));
        Assert.Equal("not_found", missing.Code);
    }

    private void SkipWithoutServer()
    {
        if (_skill is null)
        {
            Assert.Skip($"Set {Variable} to a PostgreSQL connection string to run the integration tests.");
        }
    }
}
