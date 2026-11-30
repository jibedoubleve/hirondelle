using System.Data;
using Hirondelle.Journal;
using Microsoft.Extensions.Logging;

namespace Hirondelle.Managers;

internal class SqlManager
{
    #region Fields

    private const string CreateTableSql = $"""
                                           create table {TableName} (
                                               script     text primary key,
                                               sha256     text not null,
                                               content    text not null,
                                               applied_at text not null default(strftime('%Y-%m-%dT%H:%M:%fZ', 'now'))
                                           );
                                           """;

    private const string TableName = "__migration_history";

    private readonly IDbConnection _connection;
    private readonly ILogger<SqlManager> _logger;

    #endregion

    #region Constructors

    public SqlManager(IDbConnection connection, ILoggerFactory loggerFactory)
    {
        _connection = connection;
        _logger =  loggerFactory.CreateLogger<SqlManager>();
    }

    #endregion

    #region Methods

    private bool TableExists()
    {
        const string checkTableSql =
            $"select count(*) from sqlite_schema where type = 'table' and name = '{TableName}';";

        if (_connection.State != ConnectionState.Open)
        {
            _connection.Open();
        }

        using var command = _connection.CreateCommand();
        command.CommandText = checkTableSql;
        var count = command.ExecuteScalar() as long?;

        return count > 0;
    }

    public void EnsureMigrationHistoryTable()
    {
        if (TableExists()) { return; }

        _logger.LogInformation("Creating migration history table.");
        using var command = _connection.CreateCommand();
        command.CommandText = CreateTableSql;
        command.ExecuteNonQuery();
    }

    public IReadOnlyCollection<JournalEntry> ReadJournal()
    {
        const string sql = $"select script, sha256 from {TableName}";
        if (_connection.State != ConnectionState.Open)
        {
            _connection.Open();
        }

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var entries = new List<JournalEntry>();
        while (reader.Read())
            entries.Add(new JournalEntry(
                reader.GetString(0),
                reader.GetString(1))
            );

        return entries;
    }

    #endregion
}