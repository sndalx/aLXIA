using System.ComponentModel;
using System.Globalization;
using System.Text;
using Npgsql;
using aLX.IA.Secrets;

namespace aLX.IA.Database;

/// <summary>
/// Read-only access to PostgreSQL databases: list and describe tables, and run queries that return
/// rows. Every call runs in a read-only transaction with a statement timeout that is rolled back at
/// the end, and a query can only be one statement that returns rows (it runs behind a cursor). The
/// last line of defense is the database role, which should only be able to read (ADR-0003).
/// </summary>
public sealed class DatabaseSkill : IAsyncDisposable, IDisposable
{
    private const string CursorName = "alxia_query";
    private const string CursorPrefix = "DECLARE " + CursorName + " NO SCROLL CURSOR FOR ";

    private readonly DatabaseSkillOptions _options;
    private readonly Dictionary<string, NpgsqlDataSource> _sources;

    public DatabaseSkill(DatabaseSkillOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Targets.Count == 0)
        {
            throw new ArgumentException("At least one database target is required.", nameof(options));
        }

        _options = options;
        _sources = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (alias, target) in options.Targets)
        {
            NpgsqlConnectionStringBuilder builder;
            try
            {
                builder = new NpgsqlConnectionStringBuilder(target.ConnectionString);
            }
            catch (ArgumentException)
            {
                // The connection string is a secret: the error names the alias only.
                Dispose();
                throw new ArgumentException($"The connection string of database target '{alias}' is not valid.", nameof(options));
            }

            if (target.PasswordSecret is not null && !string.IsNullOrEmpty(builder.Password))
            {
                Dispose();
                throw new ArgumentException($"Database target '{alias}' has a password in its connection string and a password secret: keep only one.", nameof(options));
            }

            builder.ApplicationName = "aLXIA";
            builder.Timeout = (int)Math.Ceiling(options.ConnectTimeout.TotalSeconds);
            builder.CommandTimeout = (int)Math.Ceiling(options.StatementTimeout.TotalSeconds) + 5;
            var sourceBuilder = new NpgsqlDataSourceBuilder(builder.ConnectionString);
            if (target.PasswordSecret is { } passwordSecret)
            {
                // Asked each time a physical connection opens, so a rotated password is picked up.
                var secrets = options.Secrets;
                var name = alias;
                sourceBuilder.UsePasswordProvider(
                    _ => secrets.GetRequiredSecretAsync(passwordSecret, name).AsTask().GetAwaiter().GetResult(),
                    (_, cancellationToken) => secrets.GetRequiredSecretAsync(passwordSecret, name, cancellationToken));
            }

            _sources[alias] = sourceBuilder.Build();
        }
    }

    [Tool("db_list_targets", ToolEffect.Read)]
    [Description("Lista las bases de datos disponibles (alias y descripción). Úsala primero si no conoces el alias.")]
    public DatabaseTargetList ListTargets() =>
        new([.. _options.Targets
            .OrderBy(target => target.Key, StringComparer.OrdinalIgnoreCase)
            .Select(target => new DatabaseTargetInfo(target.Key, target.Value.Description))]);

    [Tool("db_list_tables", ToolEffect.Read)]
    [Description("Lista las tablas y vistas de una base de datos, con su esquema, tipo, filas estimadas, si se pueden leer y su comentario. Sin esquema, lista todos menos los del sistema.")]
    public Task<TableList> ListTablesAsync(
        [Description("Alias de la base de datos.")] string target,
        [Description("Esquema, por ejemplo public. Vacío para todos.")] string schema = "",
        CancellationToken cancellationToken = default)
    {
        var source = GetSource(target);
        var filter = schema?.Trim() ?? "";

        return RunReadOnlyAsync(target, source, async (connection, transaction) =>
        {
            const string Sql =
                """
                SELECT n.nspname, c.relname, c.relkind, c.reltuples::bigint,
                       has_table_privilege(c.oid, 'SELECT'), obj_description(c.oid, 'pg_class')
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f')
                  AND (CASE WHEN $1 = ''
                            THEN n.nspname NOT IN ('pg_catalog', 'information_schema')
                                 AND n.nspname NOT LIKE 'pg\_toast%' AND n.nspname NOT LIKE 'pg\_temp%'
                            ELSE n.nspname = $1 END)
                ORDER BY n.nspname, c.relname
                LIMIT $2
                """;

            await using var command = new NpgsqlCommand(Sql, connection, transaction)
            {
                Parameters = { new() { Value = filter }, new() { Value = _options.MaxTables + 1 } },
            };

            var tables = new List<TableInfo>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var estimate = reader.GetInt64(3);
                tables.Add(new TableInfo(
                    reader.GetString(0),
                    reader.GetString(1),
                    RelationKind(reader.GetChar(2)),
                    estimate < 0 ? null : estimate,
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }

            var truncated = tables.Count > _options.MaxTables;
            if (truncated)
            {
                tables.RemoveAt(tables.Count - 1);
            }

            return new TableList(target, filter.Length == 0 ? null : filter, tables, truncated);
        }, cancellationToken);
    }

    [Tool("db_describe_table", ToolEffect.Read)]
    [Description("Describe una tabla o vista: columnas con su tipo, si admiten nulos, valor por defecto y comentario; claves primarias y ajenas, restricciones e índices.")]
    public Task<TableDescription> DescribeTableAsync(
        [Description("Alias de la base de datos.")] string target,
        [Description("Nombre de la tabla o vista. Admite 'esquema.tabla'.")] string table,
        [Description("Esquema. Vacío para buscarla en todos.")] string schema = "",
        CancellationToken cancellationToken = default)
    {
        var source = GetSource(target);
        var name = table?.Trim() ?? "";
        var filter = schema?.Trim() ?? "";
        if (filter.Length == 0 && name.Split('.') is [var qualifier, var unqualified])
        {
            (filter, name) = (qualifier, unqualified);
        }

        if (name.Length == 0)
        {
            throw new ToolException("invalid_argument", "table must not be empty.");
        }

        return RunReadOnlyAsync(target, source, async (connection, transaction) =>
        {
            const string FindSql =
                """
                SELECT c.oid, n.nspname, c.relname, c.relkind, obj_description(c.oid, 'pg_class')
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relname = $1 AND ($2 = '' OR n.nspname = $2) AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
                ORDER BY n.nspname
                LIMIT 20
                """;

            var found = new List<(uint Oid, string Schema, string Name, char Kind, string? Comment)>();
            await using (var command = new NpgsqlCommand(FindSql, connection, transaction)
            {
                Parameters = { new() { Value = name }, new() { Value = filter } },
            })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found.Add((reader.GetFieldValue<uint>(0), reader.GetString(1), reader.GetString(2), reader.GetChar(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
                }
            }

            if (found.Count == 0)
            {
                throw new ToolException(
                    "not_found",
                    filter.Length == 0
                        ? $"There is no table or view '{name}'. Use db_list_tables to see them."
                        : $"There is no table or view '{name}' in schema '{filter}'. Use db_list_tables to see them.");
            }

            if (found.Count > 1)
            {
                throw new ToolException(
                    "ambiguous",
                    $"'{name}' exists in several schemas: {string.Join(", ", found.Select(f => f.Schema))}. Give the schema.");
            }

            var relation = found[0];

            const string ColumnsSql =
                """
                SELECT a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
                       pg_get_expr(d.adbin, d.adrelid), col_description(a.attrelid, a.attnum)
                FROM pg_attribute a
                LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
                WHERE a.attrelid = $1 AND a.attnum > 0 AND NOT a.attisdropped
                ORDER BY a.attnum
                """;

            var columns = new List<ColumnInfo>();
            await using (var command = new NpgsqlCommand(ColumnsSql, connection, transaction) { Parameters = { new() { Value = relation.Oid } } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    columns.Add(new ColumnInfo(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetBoolean(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4)));
                }
            }

            const string ConstraintsSql =
                """
                SELECT conname, contype, pg_get_constraintdef(oid)
                FROM pg_constraint
                WHERE conrelid = $1 AND contype IN ('p', 'f', 'u', 'c', 'x')
                ORDER BY CASE contype WHEN 'p' THEN 0 WHEN 'f' THEN 1 ELSE 2 END, conname
                """;

            var constraints = new List<ConstraintInfo>();
            await using (var command = new NpgsqlCommand(ConstraintsSql, connection, transaction) { Parameters = { new() { Value = relation.Oid } } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    constraints.Add(new ConstraintInfo(reader.GetString(0), ConstraintKind(reader.GetChar(1)), reader.GetString(2)));
                }
            }

            const string IndexesSql =
                """
                SELECT ic.relname, pg_get_indexdef(i.indexrelid)
                FROM pg_index i
                JOIN pg_class ic ON ic.oid = i.indexrelid
                WHERE i.indrelid = $1
                ORDER BY ic.relname
                """;

            var indexes = new List<IndexInfo>();
            await using (var command = new NpgsqlCommand(IndexesSql, connection, transaction) { Parameters = { new() { Value = relation.Oid } } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    indexes.Add(new IndexInfo(reader.GetString(0), reader.GetString(1)));
                }
            }

            return new TableDescription(
                target,
                relation.Schema,
                relation.Name,
                RelationKind(relation.Kind),
                relation.Comment,
                columns,
                constraints,
                indexes);
        }, cancellationToken);
    }

    [Tool("db_query", ToolEffect.Read)]
    [Description("Ejecuta una consulta SQL de PostgreSQL que devuelve filas (SELECT, WITH, VALUES o TABLE) y devuelve columnas y filas como texto. Una sola sentencia por llamada, en una transacción de solo lectura. Si 'truncated' es true hay más filas: afina la consulta con WHERE, LIMIT o agregados.")]
    public Task<QueryResult> QueryAsync(
        [Description("Alias de la base de datos.")] string target,
        [Description("Consulta SQL de PostgreSQL. Una sola sentencia.")] string sql,
        [Description("Número máximo de filas a devolver.")] int maxRows = 100,
        CancellationToken cancellationToken = default)
    {
        var source = GetSource(target);
        var statement = (sql ?? "").Trim().TrimEnd(';').TrimEnd();
        if (statement.Length == 0)
        {
            throw new ToolException("invalid_argument", "sql must not be empty.");
        }

        var limit = Math.Clamp(maxRows, 1, _options.MaxRows);

        return RunReadOnlyAsync(target, source, async (connection, transaction) =>
        {
            // A cursor takes only a query that returns rows, and lets us fetch just what we return.
            // A batch command is sent as it is: the server rejects more than one statement in it.
            await using (var declare = new NpgsqlBatch(connection, transaction) { BatchCommands = { new(CursorPrefix + statement) } })
            {
                await declare.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var fetchSql = string.Create(CultureInfo.InvariantCulture, $"FETCH FORWARD {limit + 1} FROM {CursorName}");

            // Every value comes back as PostgreSQL writes it as text, whatever its type.
            await using var fetch = new NpgsqlCommand(fetchSql, connection, transaction) { AllResultTypesAreUnknown = true };
            await using var reader = await fetch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            var columns = Enumerable.Range(0, reader.FieldCount)
                .Select(i => new QueryColumn(reader.GetName(i), reader.GetDataTypeName(i)))
                .ToList();

            var rows = new List<IReadOnlyList<string?>>();
            var budget = _options.MaxResultBytes;
            var truncated = false;

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (rows.Count == limit)
                {
                    truncated = true;
                    break;
                }

                var row = new string?[reader.FieldCount];
                var size = 8;
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = reader.IsDBNull(i) ? null : Cut(reader.GetString(i));
                    size += (row[i] is { } value ? Encoding.UTF8.GetByteCount(value) : 4) + 3;
                }

                if (size > budget && rows.Count > 0)
                {
                    truncated = true;
                    break;
                }

                rows.Add(row);
                budget -= size;
            }

            return new QueryResult(target, columns, rows, truncated);
        }, cancellationToken, positionOffset: CursorPrefix.Length);
    }

    public void Dispose()
    {
        foreach (var source in _sources.Values)
        {
            source.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var source in _sources.Values)
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs the work in a read-only transaction with the statement timeout, and rolls it back:
    /// nothing a call does is ever kept.
    /// </summary>
    private async Task<T> RunReadOnlyAsync<T>(
        string target,
        NpgsqlDataSource source,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> work,
        CancellationToken cancellationToken,
        int positionOffset = 0)
    {
        try
        {
            await using var connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var timeout = (long)_options.StatementTimeout.TotalMilliseconds;
            var setupSql = string.Create(CultureInfo.InvariantCulture, $"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = {timeout}");
            await using (var setup = new NpgsqlCommand(setupSql, connection, transaction))
            {
                await setup.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var result = await work(connection, transaction).ConfigureAwait(false);
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (PostgresException ex)
        {
            throw Translate(target, ex, positionOffset);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.Net.Sockets.SocketException)
        {
            // The message of a connection error names the host: it stays out of what the model sees.
            throw new ToolException("connection_failed", $"Could not connect to the database of target '{target}'.");
        }
    }

    private ToolException Translate(string target, PostgresException exception, int positionOffset)
    {
        var state = exception.SqlState;
        if (state.StartsWith("08", StringComparison.Ordinal) || state.StartsWith("28", StringComparison.Ordinal) || state == "3D000")
        {
            return new ToolException("connection_failed", $"Could not connect to the database of target '{target}' ({state}).");
        }

        var message = new StringBuilder(exception.MessageText);
        var position = exception.Position - positionOffset;
        if (exception.Position > 0 && position > 0)
        {
            message.Append(CultureInfo.InvariantCulture, $" (at character {position} of the query)");
        }

        if (!string.IsNullOrEmpty(exception.Hint))
        {
            message.Append(". Hint: ").Append(exception.Hint);
        }

        return state switch
        {
            "57014" => new ToolException(
                "timeout",
                $"The query ran longer than {_options.StatementTimeout.TotalSeconds:0} s and was canceled. Narrow it."),
            "25006" => new ToolException("read_only", $"Only reading is allowed: {message}"),
            "42501" => new ToolException("permission_denied", message.ToString()),
            "42601" when exception.MessageText.Contains("multiple commands", StringComparison.OrdinalIgnoreCase) => new ToolException(
                "multiple_statements",
                "Send one statement per call."),
            "42601" when positionOffset > 0 && position <= 1 => new ToolException(
                "not_a_query",
                $"{message}. Only statements that return rows are accepted (SELECT, WITH, VALUES, TABLE)."),
            _ => new ToolException("query_error", $"{state}: {message}"),
        };
    }

    private NpgsqlDataSource GetSource(string target) =>
        target is not null && _sources.TryGetValue(target.Trim(), out var source)
            ? source
            : throw new ToolException(
                "unknown_target",
                $"There is no database target '{target}'. Available: {string.Join(", ", _sources.Keys.Order(StringComparer.OrdinalIgnoreCase))}.");

    private string Cut(string value) =>
        value.Length <= _options.MaxCellLength ? value : string.Concat(value.AsSpan(0, _options.MaxCellLength), "…");

    private static string RelationKind(char kind) => kind switch
    {
        'r' => "table",
        'p' => "partitioned_table",
        'v' => "view",
        'm' => "materialized_view",
        'f' => "foreign_table",
        _ => "other",
    };

    private static string ConstraintKind(char kind) => kind switch
    {
        'p' => "primary_key",
        'f' => "foreign_key",
        'u' => "unique",
        'c' => "check",
        'x' => "exclusion",
        _ => "other",
    };
}
