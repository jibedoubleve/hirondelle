using System.Data;
using System.Reflection;
using Hirondelle.Extensions;
using Hirondelle.Journal;
using Hirondelle.Scripts;
using Microsoft.Extensions.Logging;

namespace Hirondelle.Engine;

internal class SqliteMigrator : IMigrator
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

    private static void EnsureHistoryIsEmpty(MigrationEngine engine)
    {
        if (engine.ReadJournal().Count > 0)
        {
            throw new MigrationException(
                "Cannot baseline a database already managed by Hirondelle: the journal is not empty.");
        }
    }

    private IEnumerable<string> Migrate(IDbConnection connection, ScriptCollection scripts)
        => WithinConnectionScope<IEnumerable<string>>(
            connection,
            cnn => MigrateDatabase(cnn, scripts)
        );

    private IEnumerable<string> MigrateDatabase(IDbConnection cnn, ScriptCollection scripts)
    {
        var migrationEngine = new MigrationEngine(cnn, _loggerFactory);

        migrationEngine.EnsureMigrationHistoryTable();
        var journal = migrationEngine.ReadJournal();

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
            var checker = new IntegrityChecker(cnn);
            _logger.LogReferentialIntegrityIfAny(checker.GetViolations());
        }

        var applied = new List<string>();

        foreach (var script in pending)
        {
            migrationEngine.ExecuteScript(script);
            applied.Add(script.Info.FileName);
            _logger.LogInformation("Applied script '{Script}'", script.Info.FileName);
        }

        return applied;
    }

    private IEnumerable<string> MigrateHistory(IDbConnection cnn, ScriptCollection scripts)
    {
        var migrationEngine = new MigrationEngine(cnn, _loggerFactory);
        migrationEngine.EnsureMigrationHistoryTable();
        EnsureHistoryIsEmpty(migrationEngine);

        var applied = migrationEngine.SetHistory(scripts);

        _logger.LogInformation(
            "Baseline with {Count} scripts in history",
            applied.Count
        );

        return applied;
    }

    private T WithinConnectionScope<T>(IDbConnection connection, Func<IDbConnection, T> process)
    {
        var isClosed = connection.EnsureOpen();

        try
        {
            connection.EnsureSqlite();
            var isForeignKeyEnforced = connection.GetForeignKey();
            try
            {
                connection.SetForeignKey(false);
                return process(connection);
            }
            finally { connection.SetForeignKey(isForeignKeyEnforced); }
        }
        finally
        {
            if (isClosed) { connection.Close(); }
        }
    }

    /// <inheritdoc />
    public IEnumerable<string> Baseline(
        IDbConnection connection, Assembly assembly, Version target, string prefix = "Hirondelle")
    {
        target = target.Normalize();
        var scripts = ScriptProvider.Fetch(assembly, prefix)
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
            cnn => MigrateHistory(cnn, scripts)
        );
    }

    /// <inheritdoc />
    public IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle")
    {
        var scripts = ScriptProvider.Fetch(assembly, prefix);
        return Migrate(connection, scripts);
    }

    /// <inheritdoc />
    public IEnumerable<string> Migrate(IDbConnection connection, DirectoryInfo directory)
    {
        var scripts = FileScriptProvider.Fetch(directory);
        return Migrate(connection, scripts);
    }

    #endregion
}