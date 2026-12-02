using System.Data;
using System.Data.Common;
using System.Reflection;
using Hirondelle.Extensions;
using Hirondelle.Journal;
using Hirondelle.Managers;
using Hirondelle.Scripts;
using Hirondelle.Tests.Utils;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Managers;

public sealed class MigrationManagerTests : IDisposable
{
    #region Fields

    // 0.1.0 creates 'users', 0.2.0 adds the 'email' column, 1.0.0 inserts one user
    private const string ExecutablePrefix = @"Hirondelle\Migrations\Executable";

    // 0.1.0 creates 'users', 0.2.0 inserts a user then fails, 0.3.0 creates 'orders'
    private const string FailingPrefix = @"Hirondelle\Migrations\Failing";

    private DbConnection _connection;
    private readonly MigrationManager _migrator;

    #endregion

    #region Constructors

    public MigrationManagerTests()
    {
        // In-memory database lives as long as the connection stays open
        _connection = Provider.MicrosoftDataSqlite.CreateConnection(ProviderExtensions.InMemory);

        _migrator = new MigrationManager(Substitute.For<ILoggerFactory>());
    }

    #endregion

    #region Methods

    private void Apply(string fileName, string? hash = null)
    {
        var script = Scripts(ExecutablePrefix).Single(s => s.Info.FileName == fileName);
        InsertJournal(fileName, hash ?? script.Hash);
    }

    private void EnsureTable() =>
        new SqlManager(_connection, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();

    private void ExecuteNonQuery(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private object? ExecuteScalar(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private void InsertJournal(string script, string hash)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            "insert into __migration_history (script, sha256, content) values (@script, @sha256, @content)";
        command.CreateParameter("@script", script);
        command.CreateParameter("@sha256", hash);
        command.CreateParameter("@content", "dummy sql");
        command.ExecuteNonQuery();
    }

    private long JournalCount() => (long)ExecuteScalar("select count(*) from __migration_history")!;

    private List<(string Script, string Hash, string Content)> ReadJournal()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "select script, sha256, content from __migration_history";
        using var reader = command.ExecuteReader();

        var rows = new List<(string, string, string)>();
        while (reader.Read()) { rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2))); }

        return rows;
    }

    private IEnumerable<string> Migrate(string prefix = ExecutablePrefix) =>
        _migrator.Migrate(_connection, Assembly.GetExecutingAssembly(), prefix);

    private static IReadOnlyList<Script> Scripts(string prefix) =>
        [.. ScriptManager.Fetch(Assembly.GetExecutingAssembly(), prefix)];

    private bool TableExists(string table) =>
        (long)ExecuteScalar($"select count(*) from sqlite_master where type = 'table' and name = '{table}'")! == 1;

    // Replaces the default connection with an in-memory database of the given provider
    private void Use(Provider provider)
    {
        _connection.Dispose();
        _connection = provider.CreateConnection(ProviderExtensions.InMemory);
    }

    // An open connection to another database engine: the SQLite version query fails as SQLite reports no error
    private static (IDbConnection Connection, DbException Error) NonSqliteConnection()
    {
        var error = new FakeDbException();
        var command = Substitute.For<IDbCommand>();
        command.ExecuteScalar().Throws(error);

        var connection = Substitute.For<IDbConnection>();
        connection.State.Returns(ConnectionState.Open);
        connection.CreateCommand().Returns(command);

        return (connection, error);
    }

    public void Dispose() => _connection.Dispose();

    #endregion

    #region Database check

    [Fact]
    public void When_database_is_not_sqlite_Then_not_supported_exception_wraps_the_provider_error()
    {
        // arrange
        var (connection, error) = NonSqliteConnection();

        // act
        var act = () => _migrator.Migrate(connection, Assembly.GetExecutingAssembly(), ExecutablePrefix);
        var ex = act.ShouldThrow<NotSupportedException>();

        // assert
        ex.InnerException.ShouldBeSameAs(error);
    }

    [Fact]
    public void When_database_is_not_sqlite_Then_nothing_else_is_executed()
    {
        // arrange
        var (connection, _) = NonSqliteConnection();

        // act
        var act = () => _migrator.Migrate(connection, Assembly.GetExecutingAssembly(), ExecutablePrefix);
        act.ShouldThrow<NotSupportedException>();

        // assert: only the version query was created, neither the journal nor any script was touched
        connection.Received(1).CreateCommand();
        connection.DidNotReceive().BeginTransaction();
    }

    #endregion

    #region Validation

    [Fact]
    public void When_database_is_new_Then_no_exception_is_thrown()
    {
        // arrange & act
        var act = () => Migrate();

        // assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void When_database_is_new_Then_migration_history_table_is_created()
    {
        // arrange & act
        Migrate();

        // assert
        TableExists("__migration_history").ShouldBeTrue();
    }

    [Fact]
    public void When_every_script_is_already_applied_Then_no_exception_is_thrown()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql");
        Apply("0.2.0_add_email.sql");
        Apply("1.0.0_seed_users.sql");

        // act
        var act = () => Migrate();

        // assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void When_an_applied_script_was_modified_Then_validation_exception_reports_hash_mismatch()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql", hash: "not-the-real-hash");

        // act
        var ex = Should.Throw<MigrationValidationException>(() => Migrate());

        // assert
        var error = ex.Errors.ShouldHaveSingleItem();
        error.Script.ShouldBe("0.1.0_create_users.sql");
        error.Kind.ShouldBe(ValidationErrorKind.HashMismatch);
    }

    [Fact]
    public void When_an_applied_script_is_missing_from_resources_Then_validation_exception_reports_missing_resource()
    {
        // arrange
        EnsureTable();
        InsertJournal("0.0.1_Removed.sql", "some-hash");

        // act
        var ex = Should.Throw<MigrationValidationException>(() => Migrate());

        // assert
        var error = ex.Errors.ShouldHaveSingleItem();
        error.Script.ShouldBe("0.0.1_Removed.sql");
        error.Kind.ShouldBe(ValidationErrorKind.MissingResource);
    }

    [Fact]
    public void When_a_pending_script_has_a_lower_version_than_the_latest_applied_Then_validation_exception_reports_it()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql");
        Apply("1.0.0_seed_users.sql"); // 0.2.0_add_email.sql stays pending

        // act
        var ex = Should.Throw<MigrationValidationException>(() => Migrate());

        // assert
        var error = ex.Errors.ShouldHaveSingleItem();
        error.Script.ShouldBe("0.2.0_add_email.sql");
        error.Kind.ShouldBe(ValidationErrorKind.VersionBelowLatest);
    }

    [Fact]
    public void When_several_validation_errors_occur_Then_all_of_them_are_reported()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql", hash: "not-the-real-hash");
        InsertJournal("0.0.1_Removed.sql", "some-hash");
        Apply("1.0.0_seed_users.sql"); // 0.2.0_add_email.sql stays pending with a lower version

        // act
        var ex = Should.Throw<MigrationValidationException>(() => Migrate());

        // assert
        ex.Errors.Select(e => (e.Script, e.Kind))
          .ShouldBe(
              [
                  ("0.1.0_create_users.sql", ValidationErrorKind.HashMismatch),
                  ("0.0.1_Removed.sql", ValidationErrorKind.MissingResource),
                  ("0.2.0_add_email.sql", ValidationErrorKind.VersionBelowLatest)
              ],
              ignoreOrder: true
          );
    }

    [Fact]
    public void When_validation_fails_Then_no_script_is_executed()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql", hash: "not-the-real-hash");

        // act
        Should.Throw<MigrationValidationException>(() => Migrate());

        // assert
        JournalCount().ShouldBe(1);
        TableExists("users").ShouldBeFalse();
    }

    #endregion

    #region Execution

    [Fact]
    public void When_database_is_new_Then_every_script_is_executed()
    {
        // arrange & act
        Migrate();

        // assert
        TableExists("users").ShouldBeTrue();
        ExecuteScalar("select email from users where name = 'alice'").ShouldBe("alice@example.com");
    }

    [Fact]
    public void When_scripts_are_executed_Then_each_one_is_written_in_the_journal()
    {
        // arrange
        var scripts = Scripts(ExecutablePrefix);

        // act
        Migrate();

        // assert
        ReadJournal().ShouldBe(
            scripts.Select(s => (s.Info.FileName, s.Hash, s.Sql)),
            ignoreOrder: true
        );
    }

    [Fact]
    public void When_some_scripts_are_already_applied_Then_only_pending_scripts_are_executed()
    {
        // arrange
        EnsureTable();
        // 0.1.0 is applied by hand: running it again would fail as 'users' already exists
        ExecuteNonQuery("create table users (id integer primary key, name text not null);");
        Apply("0.1.0_create_users.sql");

        // act
        var act = () => Migrate();

        // assert
        act.ShouldNotThrow();
        JournalCount().ShouldBe(3);
        ExecuteScalar("select count(*) from users").ShouldBe(1L);
    }

    [Fact]
    public void When_migration_runs_twice_Then_second_run_executes_nothing()
    {
        // arrange
        Migrate();

        // act
        var act = () => Migrate();

        // assert
        act.ShouldNotThrow();
        JournalCount().ShouldBe(3);
        ExecuteScalar("select count(*) from users").ShouldBe(1L); // seed not executed twice
    }

    [Fact]
    public void When_database_is_new_Then_every_applied_script_is_returned()
    {
        // arrange & act
        var applied = Migrate();

        // assert
        applied.ShouldBe(["0.1.0_create_users.sql", "0.2.0_add_email.sql", "1.0.0_seed_users.sql"]);
    }

    [Fact]
    public void When_every_script_is_already_applied_Then_no_script_is_returned()
    {
        // arrange
        Migrate();

        // act
        var applied = Migrate();

        // assert
        applied.ShouldBeEmpty();
    }

    [Fact]
    public void When_some_scripts_are_already_applied_Then_only_pending_scripts_are_returned()
    {
        // arrange
        EnsureTable();
        // 0.1.0 is applied by hand: running it again would fail as 'users' already exists
        ExecuteNonQuery("create table users (id integer primary key, name text not null);");
        Apply("0.1.0_create_users.sql");

        // act
        var applied = Migrate();

        // assert
        applied.ShouldBe(["0.2.0_add_email.sql", "1.0.0_seed_users.sql"]);
    }

    [Fact]
    public void When_scripts_are_applied_Then_they_are_returned_in_version_order()
    {
        // arrange
        // Resource names sort as 0.10.0, 0.9.0, SubDir\0.9.5: the version order differs
        const string orderedPrefix = @"Hirondelle\Migrations\Ordered";

        // act
        var applied = Migrate(orderedPrefix);

        // assert
        applied.ShouldBe(["0.9.0_create_first.sql", "0.9.5_create_second.sql", "0.10.0_create_third.sql"]);
    }

    [Fact]
    public void When_scripts_are_applied_Then_returned_scripts_match_the_journal()
    {
        // arrange & act
        var applied = Migrate();

        // assert
        applied.ShouldBe(ReadJournal().Select(e => e.Script), ignoreOrder: true);
    }

    #endregion

    #region Failure

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_a_script_fails_Then_exception_is_thrown(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        var act = () => Migrate(FailingPrefix);

        // assert: the provider's own exception reaches the caller
        act.ShouldThrow<DbException>().ShouldBeOfType(provider.ExceptionType());
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_a_script_fails_Then_its_changes_are_rolled_back(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        Should.Throw<Exception>(() => Migrate(FailingPrefix));

        // assert
        // The first statement of 0.2.0_broken.sql succeeded before the second one failed
        ExecuteScalar("select count(*) from users").ShouldBe(0L);
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_a_script_fails_Then_it_is_not_written_in_the_journal(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        Should.Throw<Exception>(() => Migrate(FailingPrefix));

        // assert
        ReadJournal().Select(r => r.Script).ShouldNotContain("0.2.0_broken.sql");
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_a_script_fails_Then_scripts_applied_before_are_kept(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        Should.Throw<Exception>(() => Migrate(FailingPrefix));

        // assert
        TableExists("users").ShouldBeTrue();
        ReadJournal().Select(r => r.Script).ShouldBe(["0.1.0_create_users.sql"]);
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_a_script_fails_Then_following_scripts_are_not_executed(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        Should.Throw<Exception>(() => Migrate(FailingPrefix));

        // assert
        TableExists("orders").ShouldBeFalse();
    }

    #endregion

    #region Nested types

    // DbException is abstract: stands for the error another engine reports on 'sqlite_version()'
    private sealed class FakeDbException() : DbException("no such function: sqlite_version");

    #endregion
}