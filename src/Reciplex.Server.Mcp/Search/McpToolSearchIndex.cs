using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Reciplex.Server.Mcp.Catalog;

namespace Reciplex.Server.Mcp.Search;

/// <summary>
/// Loads workflow tool metadata into an in-memory SQLite FTS5 index and searches it.
/// </summary>
public sealed partial class McpToolSearchIndex : IAsyncDisposable
{
    /// <summary>
    /// The FTS5 schema for the workflow tool metadata.
    /// </summary>
    private const string CreateFtsTableSql = """
        CREATE VIRTUAL TABLE mcp_tools_fts USING fts5(
            name,
            category,
            summary,
            content='mcp_tools',
            content_rowid='id',
            tokenize='unicode61 remove_diacritics 2'
        );
        """;

    /// <summary>
    /// Populates the FTS5 index from the base table.
    /// </summary>
    private const string RebuildFtsIndexSql =
        "INSERT INTO mcp_tools_fts(mcp_tools_fts) VALUES('rebuild');";

    /// <summary>
    /// Ranks permitted matching tools by exact name, name match, then other matches.
    /// </summary>
    private const string SearchSqlTemplate = """
        SELECT t.name AS "Value"
        FROM mcp_tools AS t
        WHERE t.name IN ({permittedNames})
            AND (
                t.id IN (
                    SELECT rowid
                    FROM mcp_tools_fts
                    WHERE mcp_tools_fts MATCH @match
                )
                OR instr(lower(t.name), @rawLower) > 0
                OR instr(replace(lower(t.name), '_', ' '), @normalizedLower) > 0
            )
        ORDER BY
            CASE
                WHEN lower(t.name) = @rawLower
                    OR replace(lower(t.name), '_', ' ') = @normalizedLower THEN 0
                WHEN instr(lower(t.name), @rawLower) > 0
                    OR instr(replace(lower(t.name), '_', ' '), @normalizedLower) > 0 THEN 1
                ELSE 2
            END,
            t.name COLLATE BINARY ASC;
        """;

    /// <summary>
    /// The in-memory connection string shared by the index connections.
    /// </summary>
    private readonly string _connectionString;

    /// <summary>
    /// The keep-alive connection that keeps the in-memory database alive.
    /// </summary>
    private SqliteConnection? _keepAliveConnection;

    /// <summary>
    /// The index lifecycle state: 0 uninitialized/disposed, 1 initializing, 2 initialized.
    /// </summary>
    private int _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="McpToolSearchIndex"/> class.
    /// </summary>
    public McpToolSearchIndex()
    {
        SqliteConnectionStringBuilder builder = new()
        {
            DataSource = $"reciplex-mcp-tools-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
        };
        _connectionString = builder.ToString();
    }

    /// <summary>
    /// Initializes the index from the workflow catalog entries.
    /// </summary>
    /// <param name="entries">the workflow catalog entries to index</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>a task representing the initialization</returns>
    public async Task InitializeAsync(
        IReadOnlyList<McpToolEntry> entries,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
        {
            throw new InvalidOperationException("MCP tool search index is already initialized.");
        }

        SqliteConnection? connection = null;
        try
        {
            connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            _keepAliveConnection = connection;
            await using McpToolSearchDbContext context = CreateContext();
            await context.Database.EnsureCreatedAsync(cancellationToken);
            context.Tools.AddRange(
                entries
                    .OrderBy(static entry => entry.Name, StringComparer.Ordinal)
                    .Select(static entry => new McpToolSearchDbObject
                    {
                        Name = entry.Name,
                        Category = entry.Metadata.Category,
                        Summary = entry.ProtocolTool.Description ?? string.Empty,
                    })
            );
            await context.SaveChangesAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync(CreateFtsTableSql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(RebuildFtsIndexSql, cancellationToken);
            Volatile.Write(ref _state, 2);
        }
        catch
        {
            _keepAliveConnection = null;
            if (connection is not null)
            {
                await connection.DisposeAsync();
            }

            Interlocked.CompareExchange(ref _state, 0, 1);
            throw;
        }
    }

    /// <summary>
    /// Searches permitted workflow tools and returns matching tool names in ranking order.
    /// </summary>
    /// <param name="query">the non-blank search query</param>
    /// <param name="permittedNames">the caller-permitted workflow tool names</param>
    /// <param name="cancellationToken">the cancellation token</param>
    /// <returns>matching tool names in ranking order</returns>
    public async Task<IReadOnlyList<string>> SearchAsync(
        string query,
        IReadOnlyCollection<string> permittedNames,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(permittedNames);
        if (Volatile.Read(ref _state) != 2)
        {
            throw new InvalidOperationException("MCP tool search index is not initialized.");
        }

        string trimmedQuery = query.Trim();
        string matchExpression = BuildMatchExpression(trimmedQuery);
        if (matchExpression.Length == 0 || permittedNames.Count == 0)
        {
            return [];
        }

        string rawLower = trimmedQuery.ToLowerInvariant();
        string normalizedLower = NormalizeNameQuery(trimmedQuery);
        List<SqliteParameter> parameters =
        [
            new("@match", matchExpression),
            new("@rawLower", rawLower),
            new("@normalizedLower", normalizedLower),
        ];
        List<string> placeholders = [];
        int index = 0;
        foreach (string name in permittedNames)
        {
            string placeholder = $"@permittedName{index}";
            placeholders.Add(placeholder);
            parameters.Add(new SqliteParameter(placeholder, name));
            index++;
        }

        string searchSql = SearchSqlTemplate.Replace(
            "{permittedNames}",
            string.Join(", ", placeholders)
        );
        await using McpToolSearchDbContext context = CreateContext();
        List<string> names = await context
            .Database.SqlQueryRaw<string>(searchSql, [.. parameters])
            .ToListAsync(cancellationToken);
        return names;
    }

    /// <summary>
    /// Disposes the keep-alive connection and in-memory database.
    /// </summary>
    /// <returns>a task representing disposal</returns>
    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _state, 0);
        if (_keepAliveConnection is not null)
        {
            SqliteConnection connection = _keepAliveConnection;
            _keepAliveConnection = null;
            await connection.DisposeAsync();
        }
    }

    /// <summary>
    /// Creates a context connected to the shared in-memory database.
    /// </summary>
    /// <returns>the search context</returns>
    private McpToolSearchDbContext CreateContext() =>
        new(
            new DbContextOptionsBuilder<McpToolSearchDbContext>()
                .UseSqlite(_connectionString)
                .Options
        );

    /// <summary>
    /// Builds a safe FTS5 prefix-match expression from user query tokens.
    /// </summary>
    /// <param name="query">the trimmed query</param>
    /// <returns>the FTS5 match expression, or an empty string when there are no tokens</returns>
    private static string BuildMatchExpression(string query)
    {
        MatchCollection tokens = QueryMatchRegex.Matches(query);
        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(" AND ", tokens.Select(static token => $"\"{token.Value}\"*"));
    }

    /// <summary>
    /// Normalizes a query for comparison with tool names whose underscores read as spaces.
    /// </summary>
    /// <param name="query">the trimmed query</param>
    /// <returns>the normalized lowercase query</returns>
    private static string NormalizeNameQuery(string query) =>
        string.Join(
            ' ',
            QueryMatchRegex.Matches(query).Select(static token => token.Value.ToLowerInvariant())
        );

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex QueryMatchRegex { get; }
}
