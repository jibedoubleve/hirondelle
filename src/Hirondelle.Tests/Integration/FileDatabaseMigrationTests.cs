using System.Reflection;
using Hirondelle.Managers;
using Hirondelle.Scripts;
using Hirondelle.Tests.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Integration;

/// <summary>
/// Runs the migration against a database file, so that several connections
/// share the same database: persistence across runs and concurrent migrations.
/// </summary>
public sealed class FileDatabaseMigrationTests : IDisposable
{
    #region Fields

    // 0.1.0 creates 'users', 0.2.0 adds the 'email' column, 1.0.0 inserts one user
    private const string ExecutablePrefix = @"Hirondelle\Migrations\Executable";

    // Leaves time for the migration under test to start and block on the lock
    private static readonly TimeSpan BlockingDelay = TimeSpan.FromMilliseconds(500);

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"hirondelle-{Guid.NewGuid():N}.db");

    #endregion

    #region Methods

    private static void ApplyByHand(SqliteConnection connection, IEnumerable<Script> scripts)
    {
        new SqlManager(connection, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();

        foreach (var script in scripts)
        {
            ExecuteNonQuery(connection, script.Sql);

            using var command = connection.CreateCommand();
            command.CommandText =
                "insert into __migration_history (script, sha256, content) values (@script, @sha256, @content)";
            command.Parameters.AddWithValue("@script", script.Info.FileName);
            command.Parameters.AddWithValue("@sha256", script.Hash);
            command.Parameters.AddWithValue("@content", script.Sql);
            command.ExecuteNonQuery();
        }
    }

    // Pooling is disabled so that the file is released as soon as the connection is disposed
    private SqliteConnection Connect(int timeoutSeconds = 30)
    {
        var connection = new SqliteConnection($"Data Source={_path};Pooling=False;Default Timeout={timeoutSeconds}");
        connection.Open();
        return connection;
    }

    private static void ExecuteNonQuery(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? ExecuteScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private long JournalCount()
    {
        using var connection = Connect();
        return (long)ExecuteScalar(connection, "select count(*) from __migration_history")!;
    }

    // Takes the write lock with a raw statement: the connection keeps accepting commands without a transaction object
    private static void Lock(SqliteConnection connection) => ExecuteNonQuery(connection, "begin immediate;");

    private static IReadOnlyList<string> Migrate(SqliteConnection connection) =>
    [
        .. new MigrationManager(Substitute.For<ILoggerFactory>())
            .Migrate(connection, Assembly.GetExecutingAssembly(), ExecutablePrefix)
    ];

    private static IReadOnlyList<Script> Scripts() =>
        [.. ScriptManager.Fetch(Assembly.GetExecutingAssembly(), ExecutablePrefix)];

    private bool TableExists(string table)
    {
        using var connection = Connect();
        return (long)ExecuteScalar(connection,
            $"select count(*) from sqlite_schema where type = 'table' and name = '{table}'")! == 1;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    #endregion

    #region Persistence

    [CiFact]
    public void When_migration_runs_on_a_new_database_file_Then_scripts_are_persisted()
    {
        // arrange
        using (var connection = Connect()) { Migrate(connection); }

        // act & assert: a new connection sees what the first one applied
        JournalCount().ShouldBe(3);
        TableExists("users").ShouldBeTrue();
    }

    [CiFact]
    public void When_database_file_is_reopened_Then_migration_applies_nothing()
    {
        // arrange
        using (var connection = Connect()) { Migrate(connection); }

        // act
        using var reopened = Connect();
        var applied = Migrate(reopened);

        // assert
        applied.ShouldBeEmpty();
        JournalCount().ShouldBe(3);
        ExecuteScalar(reopened, "select count(*) from users").ShouldBe(1L); // seed not executed twice
    }

    #endregion

    #region Concurrency

    [CiFact]
    public async Task When_another_connection_holds_the_lock_Then_migration_waits_then_applies_its_scripts()
    {
        // arrange
        await using var other = Connect();
        Lock(other);

        // act
        var migration = Task.Run(() => {
                using var connection = Connect();
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "rollback;");
        var applied = await migration;

        // assert
        applied.Count.ShouldBe(3);
        JournalCount().ShouldBe(3);
    }

    [CiFact]
    public void When_another_connection_holds_the_lock_beyond_the_timeout_Then_busy_exception_is_thrown()
    {
        // arrange
        using var other = Connect();
        Lock(other);

        // act
        var act = () => {
            using var connection = Connect(timeoutSeconds: 1);
            return Migrate(connection);
        };

        // assert
        act.ShouldThrow<SqliteException>().SqliteErrorCode.ShouldBe(SQLitePCL.raw.SQLITE_BUSY);

        ExecuteNonQuery(other, "rollback;");
        TableExists("users").ShouldBeFalse();
    }

    // Concurrent migrations are not serialised: the migration that loses the race fails,
    // but each script runs with its journal entry in one transaction, so the data stays consistent.

    [CiFact]
    public async Task
        When_another_instance_creates_the_journal_while_migration_waits_Then_migration_fails_and_nothing_is_applied_twice()
    {
        // arrange: another instance is migrating a new database and has not committed yet
        await using var other = Connect();
        Lock(other);
        ApplyByHand(other, Scripts());

        // act
        var migration = Task.Run(() => {
                using var connection = Connect();
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "commit;");

        // assert
        var ex = await Should.ThrowAsync<MigrationConcurrencyException>(migration);
        ex.Script.ShouldBeNull();
        ex.InnerException.ShouldBeOfType<SqliteException>();
        JournalCount().ShouldBe(3);
        ExecuteScalar(other, "select count(*) from users").ShouldBe(1L);
    }

    [CiFact]
    public async Task
        When_another_instance_applies_the_scripts_while_migration_waits_Then_migration_fails_and_nothing_is_applied_twice()
    {
        // arrange: the journal already exists, another instance is applying the scripts and has not committed yet
        await using var other = Connect();
        new SqlManager(other, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();
        Lock(other);
        ApplyByHand(other, Scripts());

        // act: the migration reads a journal without these scripts, then waits for the lock
        var migration = Task.Run(() => {
                using var connection = Connect();
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "commit;");

        // assert: the first pending script is the one that loses the race
        var ex = await Should.ThrowAsync<MigrationConcurrencyException>(migration);
        ex.Script.ShouldBe("0.1.0_create_users.sql");
        ex.InnerException.ShouldBeOfType<SqliteException>();
        JournalCount().ShouldBe(3);
        ExecuteScalar(other, "select count(*) from users").ShouldBe(1L);
    }

    #endregion

    #region Dependency injection

    [CiFact]
    public void When_hirondelle_is_registered_Then_resolved_migrator_migrates_the_database()
    {
        // arrange
        using var provider = new ServiceCollection()
                             .AddLogging()
                             .AddHirondelle()
                             .BuildServiceProvider();
        var migrator = provider.GetRequiredService<IMigrator>();
        using var connection = Connect();

        // act
        var applied = migrator.Migrate(connection, Assembly.GetExecutingAssembly(), ExecutablePrefix).ToList();

        // assert
        applied.Count.ShouldBe(3);
        JournalCount().ShouldBe(3);
    }

    #endregion
}