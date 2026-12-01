using System.Data;
using System.Reflection;
using Hirondelle.Journal;
using Hirondelle.Managers;
using Microsoft.Extensions.Logging;

namespace Hirondelle;

public class SqliteMigrator : IMigrator
{
    #region Fields

    private readonly ILogger<SqliteMigrator> _logger;
    private readonly ILoggerFactory _loggerFactory;

    #endregion

    #region Constructors

    public SqliteMigrator(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<SqliteMigrator>();
    }

    #endregion

    #region Methods

    public void Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle")
    {
        var scripts = ScriptManager.Fetch(assembly, prefix);
        var sqlManager = new SqlManager(connection, _loggerFactory);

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

        foreach (var script in pending)
        {
            sqlManager.ExecuteScript(script);
        }
    }

    #endregion
}