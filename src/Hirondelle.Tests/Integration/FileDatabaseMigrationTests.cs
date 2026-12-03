using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using System.Reflection;
using Hirondelle.Engine;
using Hirondelle.Extensions;
using Hirondelle.Scripts;
using Hirondelle.Tests.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using SQLitePCL;
using Xunit;

namespace Hirondelle.Tests.Integration;

/// <summary>
///     Runs the migration against a database file, so that several connections
///     share the same database: persistence across runs and concurrent migrations.
/// </summary>
public sealed class FileDatabaseMigrationTests : IDisposable
{
    #region Fields

    // Leaves time for the migration under test to start and block on the lock
    private static readonly TimeSpan BlockingDelay = TimeSpan.FromMilliseconds(500);

    // 0.1.0 creates 'users', 0.2.0 adds the 'email' column, 1.0.0 inserts one user
    private const string ExecutablePrefix = @"Hirondelle\Migrations\Executable";

    // 0.1.0 creates 'users', 0.2.0 inserts a user then fails, 0.3.0 creates 'orders'
    private const string FailingPrefix = @"Hirondelle\Migrations\Failing";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"hirondelle-{Guid.NewGuid():N}.db");

    #endregion

    #region Methods

    private static void ApplyByHand(DbConnection connection, IEnumerable<Script> scripts)
    {
        new MigrationEngine(connection, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();

        foreach (var script in scripts)
        {
            ExecuteNonQuery(connection, script.Sql);

            using var command = connection.CreateCommand();
            command.CommandText =
                "insert into __migration_history (script, sha256, content) values (@script, @sha256, @content)";
            command.CreateParameter("@script", script.Info.FileName);
            command.CreateParameter("@sha256", script.Hash);
            command.CreateParameter("@content", script.Sql);
            command.ExecuteNonQuery();
        }
    }

    private static void ExecuteNonQuery(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? ExecuteScalar(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private long JournalCount(Provider provider)
    {
        using var connection = provider.CreateConnection(_path);
        return (long)ExecuteScalar(connection, "select count(*) from __migration_history")!;
    }

    // Takes the write lock with a raw statement: the connection keeps accepting commands without a transaction object
    private static void Lock(DbConnection connection) => ExecuteNonQuery(connection, "begin immediate;");

    private static IReadOnlyList<string> Migrate(DbConnection connection, string prefix = ExecutablePrefix) =>
    [
        .. new SqliteMigrator(Substitute.For<ILoggerFactory>())
            .Migrate(connection, Assembly.GetExecutingAssembly(), prefix)
    ];

    private static IReadOnlyList<Script> Scripts() =>
        [.. ScriptProvider.Fetch(Assembly.GetExecutingAssembly(), ExecutablePrefix)];

    private bool TableExists(Provider provider, string table)
    {
        using var connection = provider.CreateConnection(_path);
        return (long)ExecuteScalar(connection,
            $"select count(*) from sqlite_master where type = 'table' and name = '{table}'")! == 1;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    #region Dependency injection

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_hirondelle_is_registered_Then_resolved_migrator_migrates_the_database(Provider provider)
    {
        // arrange
        using var services = new ServiceCollection()
                             .AddLogging()
                             .AddHirondelle()
                             .BuildServiceProvider();
        var migrator = services.GetRequiredService<IMigrator>();
        using var connection = provider.CreateConnection(_path);

        // act
        var applied = migrator.Migrate(connection, Assembly.GetExecutingAssembly(), ExecutablePrefix).ToList();

        // assert
        applied.Count.ShouldBe(3);
        JournalCount(provider).ShouldBe(3);
    }

    #endregion

    #endregion

    #region Connection state

    // Migrate gives the connection back in the state it received it

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_connection_is_closed_Then_migration_applies_the_scripts_and_closes_it(Provider provider)
    {
        // arrange
        using var connection = provider.CreateConnection(_path);
        connection.Close();

        // act
        var applied = Migrate(connection);

        // assert
        applied.Count.ShouldBe(3);
        connection.State.ShouldBe(ConnectionState.Closed);
        JournalCount(provider).ShouldBe(3);
    }

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_connection_is_closed_and_a_script_fails_Then_connection_is_closed(Provider provider)
    {
        // arrange
        using var connection = provider.CreateConnection(_path);
        connection.Close();

        // act
        Should.Throw<DbException>(() => Migrate(connection, FailingPrefix));

        // assert
        connection.State.ShouldBe(ConnectionState.Closed);
    }

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_connection_is_open_Then_it_stays_open(Provider provider)
    {
        // arrange
        using var connection = provider.CreateConnection(_path);

        // act
        Migrate(connection);

        // assert
        connection.State.ShouldBe(ConnectionState.Open);
    }

    #endregion

    #region Persistence

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_migration_runs_on_a_new_database_file_Then_scripts_are_persisted(Provider provider)
    {
        // arrange
        using (var connection = provider.CreateConnection(_path)) { Migrate(connection); }

        // act & assert: a new connection sees what the first one applied
        JournalCount(provider).ShouldBe(3);
        TableExists(provider, "users").ShouldBeTrue();
    }

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_database_file_is_reopened_Then_migration_applies_nothing(Provider provider)
    {
        // arrange
        using (var connection = provider.CreateConnection(_path)) { Migrate(connection); }

        // act
        using var reopened = provider.CreateConnection(_path);
        var applied = Migrate(reopened);

        // assert
        applied.ShouldBeEmpty();
        JournalCount(provider).ShouldBe(3);
        ExecuteScalar(reopened, "select count(*) from users").ShouldBe(1L); // seed not executed twice
    }

    #endregion

    #region Concurrency

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public async Task When_another_connection_holds_the_lock_Then_migration_waits_then_applies_its_scripts(
        Provider provider)
    {
        // arrange
        await using var other = provider.CreateConnection(_path);
        Lock(other);

        // act
        var migration = Task.Run(() => {
                using var connection = provider.CreateConnection(_path);
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "rollback;");
        var applied = await migration;

        // assert
        applied.Count.ShouldBe(3);
        JournalCount(provider).ShouldBe(3);
    }

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_another_connection_holds_the_lock_beyond_the_timeout_Then_busy_exception_is_thrown(
        Provider provider)
    {
        // arrange
        using var other = provider.CreateConnection(_path);
        Lock(other);

        // act
        var act = () => {
            using var connection = provider.CreateConnection(_path, 1);
            return Migrate(connection);
        };

        // assert
        var ex = act.ShouldThrow<DbException>();
        ex.ShouldBeOfType(provider.ExceptionType());
        var isBusy = ex switch
        {
            SqliteException e => e.SqliteErrorCode == raw.SQLITE_BUSY,
            SQLiteException e => e.ResultCode == SQLiteErrorCode.Busy,
            _                 => false
        };
        isBusy.ShouldBeTrue();

        ExecuteNonQuery(other, "rollback;");
        TableExists(provider, "users").ShouldBeFalse();
    }

    // Concurrent migrations are not serialised: the migration that loses the race fails,
    // but each script runs with its journal entry in one transaction, so the data stays consistent.

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public async Task
        When_another_instance_creates_the_journal_while_migration_waits_Then_migration_fails_and_nothing_is_applied_twice(
            Provider provider)
    {
        // arrange: another instance is migrating a new database and has not committed yet
        await using var other = provider.CreateConnection(_path);
        Lock(other);
        ApplyByHand(other, Scripts());

        // act
        var migration = Task.Run(() => {
                using var connection = provider.CreateConnection(_path);
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "commit;");

        // assert
        var ex = await Should.ThrowAsync<MigrationConcurrencyException>(migration);
        ex.Script.ShouldBeNull();
        ex.InnerException.ShouldBeOfType(provider.ExceptionType());
        JournalCount(provider).ShouldBe(3);
        ExecuteScalar(other, "select count(*) from users").ShouldBe(1L);
    }

    [CiTheory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public async Task
        When_another_instance_applies_the_scripts_while_migration_waits_Then_migration_fails_and_nothing_is_applied_twice(
            Provider provider)
    {
        // arrange: the journal already exists, another instance is applying the scripts and has not committed yet
        await using var other = provider.CreateConnection(_path);
        new MigrationEngine(other, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();
        Lock(other);
        ApplyByHand(other, Scripts());

        // act: the migration reads a journal without these scripts, then waits for the lock
        var migration = Task.Run(() => {
                using var connection = provider.CreateConnection(_path);
                return Migrate(connection);
            },
            TestContext.Current.CancellationToken);

        await Task.Delay(BlockingDelay, TestContext.Current.CancellationToken);
        migration.IsCompleted.ShouldBeFalse(); // blocked by the lock

        ExecuteNonQuery(other, "commit;");

        // assert: the first pending script is the one that loses the race
        var ex = await Should.ThrowAsync<MigrationConcurrencyException>(migration);
        ex.Script.ShouldBe("0.1.0_create_users.sql");
        ex.InnerException.ShouldBeOfType(provider.ExceptionType());
        JournalCount(provider).ShouldBe(3);
        ExecuteScalar(other, "select count(*) from users").ShouldBe(1L);
    }

    #endregion
}