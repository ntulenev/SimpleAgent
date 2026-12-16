using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Tables;
using SQLitePCL;

namespace SimpleAgent.Tools;

/// <summary>Projects selected worksheet ranges into a disposable in-memory SQLite database.</summary>
public sealed class SqliteWorksheetReader : IWorksheetQueryReader
{
    static SqliteWorksheetReader() => Batteries_V2.Init();

    /// <inheritdoc/>
    public WorksheetQueryResult Execute(WorksheetQuery query, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(query);
        token.ThrowIfCancellationRequested();
        int opened = raw.sqlite3_open(":memory:", out var db);
        using (db)
        {
            Check(db, opened);
            Check(db, raw.sqlite3_db_config(db, raw.SQLITE_DBCONFIG_DQS_DML, 0, out _));
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_LENGTH, MAX_RECORD_BYTES);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_COLUMN, WorksheetQuery.MAX_COLUMNS);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_ATTACHED, 0);
            Check(db, raw.sqlite3_exec(db, "PRAGMA temp_store=MEMORY; BEGIN"));
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < query.Sources.Length; index++)
            {
                string alias = $"t{index + 1}";
                Import(db, alias, query.Sources[index], token);
                tables.Add(alias);
            }

            Check(db, raw.sqlite3_exec(db, "COMMIT; PRAGMA query_only=ON"));
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_EXPR_DEPTH, MAX_EXPRESSION_DEPTH);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_COMPOUND_SELECT, MAX_COMPOUND_TERMS);
            raw.sqlite3_limit(db, raw.SQLITE_LIMIT_LIKE_PATTERN_LENGTH, MAX_PATTERN_LENGTH);
            // The authorizer runs during query preparation and covers nested SELECTs as well.
            strdelegate_authorizer authorize = (_, action, first, second, _, _) =>
            {
                bool allowed = action == raw.SQLITE_SELECT ||
                    (action == raw.SQLITE_READ && tables.Contains(first)) ||
                    (action == raw.SQLITE_FUNCTION && _functions.Contains(second));
                return allowed ? raw.SQLITE_OK : raw.SQLITE_DENY;
            };
            Check(db, raw.sqlite3_set_authorizer(db, authorize, null));
            var elapsed = Stopwatch.StartNew();
            long initialMemory = raw.sqlite3_memory_used();
            int remaining = MAX_PROGRESS_CALLBACKS;
            raw.sqlite3_progress_handler(db, INSTRUCTIONS_PER_CALLBACK, _ =>
                --remaining <= 0 || elapsed.Elapsed > _deadline || token.IsCancellationRequested ||
                raw.sqlite3_memory_used() - initialMemory > MAX_MEMORY_GROWTH ? 1 : 0, null);
            try
            {
                using var statement = Prepare(db, query.Sql);
                if (raw.sqlite3_stmt_readonly(statement) == 0 || raw.sqlite3_stmt_isexplain(statement) != 0 ||
                    raw.sqlite3_column_count(statement) == 0 ||
                    raw.sqlite3_bind_parameter_count(statement) != 0)
                {
                    throw new FormatException(
                        "Supply one read-only SELECT over the selected tables, without parameters.");
                }

                return ReadRows(db, statement);
            }
            finally
            {
                token.ThrowIfCancellationRequested();
            }
        }
    }

    private static void Import(sqlite3 db, string alias, QuerySource source, CancellationToken token)
    {
        var range = source.Range;
        var columns = Enumerable.Range(range.Left, range.Right - range.Left + 1).ToArray();
        var headers = columns.Select(column => source.Sheet.At(range.Top, column).Trim()).ToArray();
        if (headers.Any(header => header.Length == 0 || header.Contains(NULL_CHARACTER)) ||
            headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Length)
        {
            throw new FormatException($"Select a range with unique, nonblank headers in {source.Origin}.");
        }

        string schema = string.Join(", ", headers.Select(name => "\"" + name.Replace("\"", "\"\"") + "\" TEXT"));
        Check(db, raw.sqlite3_exec(db, $"CREATE TABLE {alias} ({schema})"));
        string slots = string.Join(", ", columns.Select(_ => "?"));
        using var insert = Prepare(db, $"INSERT INTO {alias} VALUES ({slots})");
        for (int row = range.Top + 1; row <= range.Bottom; row++)
        {
            token.ThrowIfCancellationRequested();
            for (int index = 0; index < columns.Length; index++)
            {
                string value = source.Sheet.At(row, columns[index]);
                Check(db, value.Length == 0 ? raw.sqlite3_bind_null(insert, index + 1) :
                    raw.sqlite3_bind_text(insert, index + 1, value));
            }

            Check(db, raw.sqlite3_step(insert), raw.SQLITE_DONE);
            Check(db, raw.sqlite3_reset(insert));
        }
    }

    private static sqlite3_stmt Prepare(sqlite3 db, string sql)
    {
        int status = raw.sqlite3_prepare_v2(db, sql, out var statement, out string tail);
        if (status == raw.SQLITE_OK && !statement.IsInvalid && HasOnlyTrivia(db, tail))
        {
            return statement;
        }

        statement?.Dispose();
        Check(db, status);
        throw new FormatException("Supply exactly one SQL statement.");
    }

    private static bool HasOnlyTrivia(sqlite3 db, string tail)
    {
        if (string.IsNullOrWhiteSpace(tail))
        {
            return true;
        }

        int status = raw.sqlite3_prepare_v2(db, tail, out var extra, out _);
        using (extra)
        {
            return status == raw.SQLITE_OK && extra.IsInvalid;
        }
    }

    private static WorksheetQueryResult ReadRows(sqlite3 db, sqlite3_stmt statement)
    {
        var ordinals = Enumerable.Range(0, raw.sqlite3_column_count(statement)).ToArray();
        var columns = ordinals.Select(index => raw.sqlite3_column_name(statement, index).utf8_to_string())
            .ToImmutableArray();
        var rows = ImmutableArray.CreateBuilder<ImmutableArray<string?>>();
        int status;
        while ((status = raw.sqlite3_step(statement)) == raw.SQLITE_ROW)
        {
            if (rows.Count == MAX_ROWS)
            {
                return new WorksheetQueryResult(columns, rows.ToImmutable(), true);
            }

            rows.Add([.. ordinals.Select(index => ReadCell(statement, index))]);
        }

        Check(db, status, raw.SQLITE_DONE);
        return new WorksheetQueryResult(columns, rows.ToImmutable(), false);
    }

    private static string? ReadCell(sqlite3_stmt statement, int index)
    {
        return raw.sqlite3_column_type(statement, index) switch
        {
            raw.SQLITE_NULL => null,
            raw.SQLITE_BLOB => throw new FormatException("Select text or numeric columns instead of binary results."),
            _ => Encoding.UTF8.GetString(raw.sqlite3_column_blob(statement, index))
        };
    }

    private static void Check(sqlite3 db, int result, int expected = raw.SQLITE_OK)
    {
        if (result != expected)
        {
            string message = result == raw.SQLITE_INTERRUPT ? "Query exceeded the execution budget." :
                raw.sqlite3_errmsg(db).utf8_to_string();
            throw new FormatException(message);
        }
    }

    private const char NULL_CHARACTER = '\0';
    private const int MAX_RECORD_BYTES = 65_536;
    private const int INSTRUCTIONS_PER_CALLBACK = 1000;
    private const int MAX_PROGRESS_CALLBACKS = 2000;
    private const long MAX_MEMORY_GROWTH = 32 * 1024 * 1024;
    private const int MAX_EXPRESSION_DEPTH = 64;
    private const int MAX_COMPOUND_TERMS = 16;
    private const int MAX_PATTERN_LENGTH = 256;
    private const int MAX_ROWS = 25;
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(2);
    private static readonly HashSet<string> _functions = new(StringComparer.OrdinalIgnoreCase)
    {
        "abs", "avg", "ceil", "coalesce", "count", "cume_dist", "date", "datetime", "dense_rank", "first_value",
        "floor", "group_concat", "ifnull", "iif", "instr", "julianday", "lag", "last_value", "lead", "length",
        "like", "lower", "ltrim", "max", "min", "nth_value", "ntile", "nullif", "percent_rank", "rank", "replace",
        "round", "row_number", "rtrim", "strftime", "substr", "substring", "sum", "time", "total", "trim",
        "typeof", "unixepoch", "upper"
    };
}
