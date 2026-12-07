using aLX.IA.Secrets;

namespace aLX.IA.Database;

/// <summary>A PostgreSQL database the model may query, known to it only by its alias.</summary>
public sealed class DatabaseTarget
{
    /// <summary>
    /// Npgsql connection string. Best without the password, which then comes from
    /// <see cref="PasswordSecret"/>; with it, it is a secret the host resolves, and it is never
    /// versioned, logged or shown to the model. The user in it should be a role that can only read
    /// (see <c>docs/sql/rol-solo-lectura.sql</c>).
    /// </summary>
    public required string ConnectionString { get; set; }

    /// <summary>
    /// Name of the secret with the password, such as <c>pg-vps/password</c>, asked of
    /// <see cref="DatabaseSkillOptions.Secrets"/> each time a connection is opened.
    /// </summary>
    public string? PasswordSecret { get; set; }

    /// <summary>What the database contains, shown to the model by <c>db_list_targets</c>.</summary>
    public string? Description { get; set; }
}

public sealed class DatabaseSkillOptions
{
    /// <summary>The allowed databases, by alias. Anything else does not exist for the model.</summary>
    public Dictionary<string, DatabaseTarget> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where the secrets named by the targets are kept. Environment variables by default.</summary>
    public ISecretResolver Secrets { get; set; } = EnvironmentSecretResolver.Default;

    /// <summary>Longest a statement may run before the server cancels it.</summary>
    public TimeSpan StatementTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Longest to wait for a connection.</summary>
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Most rows one <c>db_query</c> call returns.</summary>
    public int MaxRows { get; set; } = 500;

    /// <summary>Most bytes of row text one <c>db_query</c> call returns.</summary>
    public int MaxResultBytes { get; set; } = 32 * 1024;

    /// <summary>Longest value returned in a cell; longer values are cut and marked with an ellipsis.</summary>
    public int MaxCellLength { get; set; } = 2_000;

    /// <summary>Most tables and views one <c>db_list_tables</c> call returns.</summary>
    public int MaxTables { get; set; } = 300;
}
