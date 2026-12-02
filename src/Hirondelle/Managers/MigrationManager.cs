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

    public IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle")
    {
        var scripts = ScriptManager.Fetch(assembly, prefix);

        var isClosed = connection.State != ConnectionState.Open;
        if (isClosed) { connection.Open(); }

        try
        {
            var sqlManager = new SqlManager(connection, _loggerFactory);
            sqlManager.EnsureSqlite();

            var foreignKey = connection.GetForeignKey();
            try
            {
                connection.SetForeignKey(false);

                var result = MigrateDatabase(sqlManager, scripts);
                return result;
            }
            finally { connection.SetForeignKey(foreignKey); }
        }
        finally
        {
            if (isClosed) { connection.Close(); }
        }
    }

    #endregion
}