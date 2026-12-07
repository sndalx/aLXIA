namespace aLX.IA.Database;

public sealed record DatabaseTargetInfo(string Target, string? Description);

public sealed record DatabaseTargetList(IReadOnlyList<DatabaseTargetInfo> Targets) : IBoundedResult
{
    public bool Truncated => false;

    public int? ItemCount => Targets.Count;
}

/// <param name="Kind"><c>table</c>, <c>partitioned_table</c>, <c>view</c>, <c>materialized_view</c> or <c>foreign_table</c>.</param>
/// <param name="EstimatedRows">The planner's estimate, not a count; null when the table was never analyzed.</param>
/// <param name="CanSelect">Whether the connected role may read it.</param>
public sealed record TableInfo(string Schema, string Name, string Kind, long? EstimatedRows, bool CanSelect, string? Comment);

public sealed record TableList(string Target, string? Schema, IReadOnlyList<TableInfo> Tables, bool Truncated) : IBoundedResult
{
    public int? ItemCount => Tables.Count;
}

public sealed record ColumnInfo(string Name, string Type, bool Nullable, string? Default, string? Comment);

/// <param name="Kind"><c>primary_key</c>, <c>foreign_key</c>, <c>unique</c>, <c>check</c> or <c>exclusion</c>.</param>
/// <param name="Definition">As PostgreSQL writes it, such as <c>FOREIGN KEY (equipo_id) REFERENCES equipos(id)</c>.</param>
public sealed record ConstraintInfo(string Name, string Kind, string Definition);

public sealed record IndexInfo(string Name, string Definition);

public sealed record TableDescription(
    string Target,
    string Schema,
    string Name,
    string Kind,
    string? Comment,
    IReadOnlyList<ColumnInfo> Columns,
    IReadOnlyList<ConstraintInfo> Constraints,
    IReadOnlyList<IndexInfo> Indexes) : IBoundedResult
{
    public bool Truncated => false;

    public int? ItemCount => Columns.Count;
}

public sealed record QueryColumn(string Name, string Type);

/// <param name="Rows">Each value as PostgreSQL writes it as text; null for SQL NULL.</param>
/// <param name="Truncated">True when there were more rows than returned.</param>
public sealed record QueryResult(
    string Target,
    IReadOnlyList<QueryColumn> Columns,
    IReadOnlyList<IReadOnlyList<string?>> Rows,
    bool Truncated) : IBoundedResult
{
    public int? ItemCount => Rows.Count;
}
