using System.Data;
using System.Data.Common;
using Hirondelle.Extensions;
using Hirondelle.Journal;
using Hirondelle.Scripts;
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

    private readonly IDbConnection _dbConnection;
    private readonly ILogger<SqlManager> _logger;

    #endregion

    #region Constructors

    public SqlManager(IDbConnection dbConnection, ILoggerFactory loggerFactory)
    {
        _dbConnection = dbConnection;
        _logger = loggerFactory.CreateLogger<SqlManager>();
    }

    #endregion

    #region Methods

    private void AddInJournal(IDbTransaction tx, Script script)
    {
        const string sql = $"insert into {TableName} (script, sha256, content) values (@script, @sha256, @content);";
        using var cmd = _dbConnection.CreateCommand();

        cmd.CommandText = sql;
        cmd.Transaction = tx;
        cmd.CreateParameter("@script", script.Info.FileName);
        cmd.CreateParameter("@sha256", script.Hash);
        cmd.CreateParameter("@content", script.Sql);
        cmd.ExecuteNonQuery();
    }

    private static void EnsureReferentialIntegrity(
        string script, IReadOnlyList<ForeignKeyViolation> before, IReadOnlyList<ForeignKeyViolation> after)
    {
        var result = ReferentialIntegrityManager.FindNew(before, after);
        if (result.Any())
        {
            throw new MigrationIntegrityException(script, result);
        }
    }

    private bool TableExists()
    {
        const string checkTableSql =
            $"select count(*) from sqlite_master where type = 'table' and name = '{TableName}';";

        using var command = _dbConnection.CreateCommand();
        command.CommandText = checkTableSql;
        var count = command.ExecuteScalar() as long?;

        return count > 0;
    }

    public IReadOnlyList<ForeignKeyViolation> CheckReferentialIntegrity() =>
        new ReferentialIntegrityManager(_dbConnection).Check();

    public void EnsureHistoryIsEmpty()
    {
        if (ReadJournal().Count > 0)
        {
            throw new InvalidOperationException(
                "Cannot baseline a database already managed by Hirondelle: the journal is not empty.");
        }
    }

    public void EnsureMigrationHistoryTable()
    {
        if (TableExists()) { return; }

        _logger.LogInformation("Creating migration history table.");
        using var command = _dbConnection.CreateCommand();
        command.CommandText = CreateTableSql;

        try { command.ExecuteNonQuery(); }
        catch (DbException ex) when (TableExists())
        {
            throw new MigrationConcurrencyException(ex);
        }
    }

    public void EnsureSqlite()
    {
        using var cmd = _dbConnection.CreateCommand();
        cmd.CommandText = "select sqlite_version();";
        try
        {
            cmd.ExecuteScalar();
        }
        catch (DbException ex)
        {
            throw new NotSupportedException(
                "Hirondelle only supports SQLite: the connection does not point to a SQLite database.",
                ex);
        }
    }

    public void ExecuteScript(Script script)
    {
        var referentialIntegrity = new ReferentialIntegrityManager(_dbConnection);

        using var tx = _dbConnection.BeginTransaction();
        try
        {
            var before = referentialIntegrity.Check(tx);

            using var cmd = _dbConnection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = script.Sql;
            cmd.ExecuteNonQuery();
            AddInJournal(tx, script);
            var after = referentialIntegrity.Check(tx);
            EnsureReferentialIntegrity(script.Info.FileName, before, after);
            tx.Commit();
        }
        catch (Exception ex)
        {
            tx.Rollback();

            if (ReadJournal().Any(e => e.FileName == script.Info.FileName))
            {
                throw new MigrationConcurrencyException(script.Info.FileName, ex);
            }

            _logger.LogError(ex,
                "An error occured while migrating the database. Rolled back the changes of script '{Script}'",
                script.Info.FileName
            );
            throw;
        }
    }

    public IReadOnlyCollection<JournalEntry> ReadJournal()
    {
        const string sql = $"select script, sha256 from {TableName}";

        using var cmd = _dbConnection.CreateCommand();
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

    public IReadOnlyCollection<string> SetHistory(ScriptCollection scripts)
    {
        var tx = _dbConnection.BeginTransaction();
        try
        {
            var applied = new List<string>();
            foreach (var script in scripts)
            {
                AddInJournal(tx, script);
                applied.Add(script.Info.FileName);
            }

            tx.Commit();
            return applied;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
        finally { tx.Dispose(); }
    }

    #endregion
}