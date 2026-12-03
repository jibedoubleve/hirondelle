using System.Data;
using System.Data.Common;
using Hirondelle.Extensions;
using Hirondelle.Journal;
using Hirondelle.Scripts;
using Microsoft.Extensions.Logging;

namespace Hirondelle.Engine;

internal sealed class MigrationEngine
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
    private readonly ILogger<MigrationEngine> _logger;

    #endregion

    #region Constructors

    public MigrationEngine(IDbConnection dbConnection, ILoggerFactory loggerFactory)
    {
        _dbConnection = dbConnection;
        _logger = loggerFactory.CreateLogger<MigrationEngine>();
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
        var result = IntegrityChecker.DiffViolations(before, after);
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

    public void ExecuteScript(Script script)
    {
        var referentialIntegrity = new IntegrityChecker(_dbConnection);

        using var tx = _dbConnection.BeginTransaction();
        try
        {
            var before = referentialIntegrity.GetViolations(tx);

            using var cmd = _dbConnection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = Normalize(script.Sql);
            cmd.ExecuteNonQuery();
            AddInJournal(tx, script);
            var after = referentialIntegrity.GetViolations(tx);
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

        return;

        //Hack: Fix System.Data.SQLite that crashes when no statement in script (#73)
        static string Normalize(string? sql) => "pragma noop;" + Environment.NewLine + sql;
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