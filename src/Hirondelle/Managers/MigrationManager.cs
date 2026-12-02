using System.Data;
using System.Reflection;
using Hirondelle.Extensions;
using Hirondelle.Journal;
using Hirondelle.Scripts;
using Microsoft.Extensions.Logging;

namespace Hirondelle.Managers;

internal class MigrationManager : IMigrator
{
    #region Fields

    private readonly ILogger<MigrationManager> _logger;
    private readonly ILoggerFactory _loggerFactory;

    #endregion

    #region Constructors

    public MigrationManager(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<MigrationManager>();
    }

    #endregion

    #region Methods

    private IEnumerable<string> MigrateDatabase(SqlManager sqlManager, ScriptCollection scripts)
    {
        sqlManager.EnsureMigrationHistoryTable();
        var journal = sqlManager.ReadJournal();

        var validator = new JournalValidator(journal, _loggerFactory);
        var errors = validator.Validate(scripts);

        if (errors.Any())
        {
            _logger.LogError("Migration validation failed with {ErrorCount} error(s)", errors.Count);
            throw new MigrationValidationException(errors);
        }

        var pending = scripts.ExceptBy(
            journal.Select(e => e.FileName),
            s => s.Info.FileName
        ).ToList();

        _logger.LogInformation(
            "Found {ScriptCount} scripts, {AppliedCount}  applied and {WaitingCount} awaiting.",
            scripts.Count,
            journal.Count,
            pending.Count
        );

        if (pending.Count > 0)
        {
            _logger.LogReferentialIntegrityIfAny(sqlManager.CheckReferentialIntegrity());
        }

        var applied = new List<string>();

        foreach (var script in pending)
        {
            sqlManager.ExecuteScript(script);
            applied.Add(script.Info.FileName);
            _logger.LogInformation("Applied script '{Script}'", script.Info.FileName);
        }

        return applied;
    }

    private IEnumerable<string> MigrateHistory(SqlManager sqlManager, ScriptCollection scripts)
    {
        sqlManager.EnsureMigrationHistoryTable();
        sqlManager.EnsureHistoryIsEmpty();

        var applied = sqlManager.SetHistory(scripts);

        _logger.LogInformation(
            "Baseline with {Count} scripts in history",
            applied.Count
        );

        return applied;
    }

    private T WithinConnectionScope<T>(IDbConnection connection, Func<SqlManager, T> process)
    {
        var sqlManager = new SqlManager(connection, _loggerFactory);
        
        var isClosed = connection.EnsureOpen();

        try
        {
            sqlManager.EnsureSqlite();
            var foreignKey = connection.GetForeignKey();
            try
            {
                connection.SetForeignKey(false);
                return process(sqlManager);
            }
            finally{connection.SetForeignKey(foreignKey);}
        }
        finally
        {
            if (isClosed) { connection.Close(); }
        }
    }

    public IEnumerable<string> Baseline(
        IDbConnection connection, Assembly assembly, Version target, string prefix = "Hirondelle")
    {
        target = target.Normalize();
        var scripts = ScriptManager.Fetch(assembly, prefix)
                                   .Where(x => x.Info.Version <= target)
                                   .ToScriptCollection();

        if (scripts.Count == 0)
        {
            _logger.LogWarning("No script with a version lower than or equal to {Version}: nothing to baseline.",
                target);
            return [];
        }

        return WithinConnectionScope<IEnumerable<string>>(
            connection,
            sqlManager => MigrateHistory(sqlManager, scripts)
        );
    }

    public IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle")
    {
        var scripts = ScriptManager.Fetch(assembly, prefix);

        return WithinConnectionScope<IEnumerable<string>>(
            connection,
            sqlManager => MigrateDatabase(sqlManager, scripts)
        );
    }

    #endregion
}