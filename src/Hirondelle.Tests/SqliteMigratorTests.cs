using System.Reflection;
using Hirondelle.Journal;
using Hirondelle.Managers;
using Hirondelle.Scripts;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests;

public class SqliteMigratorTests : IDisposable
{
    #region Fields

    private const string Prefix = @"Hirondelle\Migrations\Valid";

    private readonly SqliteConnection _connection;
    private readonly SqliteMigrator _migrator;
    private readonly IReadOnlyList<Script> _scripts;

    #endregion

    #region Constructors

    public SqliteMigratorTests()
    {
        // In-memory database lives as long as the connection stays open
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        _migrator = new SqliteMigrator(Substitute.For<ILoggerFactory>());
        _scripts = [.. ScriptManager.Fetch(Assembly.GetExecutingAssembly(), Prefix)];
    }

    #endregion

    #region Methods

    private void Apply(string fileName, string? hash = null)
    {
        var script = _scripts.Single(s => s.Info.FileName == fileName);
        InsertJournal(fileName, hash ?? script.Hash);
    }

    private void EnsureTable() =>
        new SqlManager(_connection, Substitute.For<ILoggerFactory>()).EnsureMigrationHistoryTable();

    private void InsertJournal(string script, string hash)
    {
        using var command = _connection.CreateCommand();
        command.CommandText =
            "insert into __migration_history (script, sha256, content) values (@script, @sha256, @content)";
        command.Parameters.AddWithValue("@script", script);
        command.Parameters.AddWithValue("@sha256", hash);
        command.Parameters.AddWithValue("@content", "dummy sql");
        command.ExecuteNonQuery();
    }

    private long JournalCount()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "select count(*) from __migration_history";
        return (long)command.ExecuteScalar()!;
    }

    private void Migrate() => _migrator.Migrate(_connection, Assembly.GetExecutingAssembly(), Prefix);

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void When_database_is_new_Then_no_exception_is_thrown()
    {
        // arrange & act
        var act = Migrate;

        // assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void When_database_is_new_Then_migration_history_table_is_created()
    {
        // arrange & act
        Migrate();

        // assert
        JournalCount().ShouldBe(0);
    }

    [Fact]
    public void When_journal_matches_resources_Then_no_exception_is_thrown()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_First_DDL.sql");
        Apply("0.1.1_Fix_DDL.sql");

        // act
        var act = Migrate;

        // assert
        act.ShouldNotThrow();
    }

    [Fact]
    public void When_an_applied_script_was_modified_Then_validation_exception_reports_hash_mismatch()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_First_DDL.sql", hash: "not-the-real-hash");

        // act
        var ex = Should.Throw<MigrationValidationException>(Migrate);

        // assert
        var error = ex.Errors.ShouldHaveSingleItem();
        error.Script.ShouldBe("0.1.0_First_DDL.sql");
        error.Kind.ShouldBe(ValidationErrorKind.HashMismatch);
    }

    [Fact]
    public void When_an_applied_script_is_missing_from_resources_Then_validation_exception_reports_missing_resource()
    {
        // arrange
        EnsureTable();
        InsertJournal("0.0.1_Removed.sql", "some-hash");

        // act
        var ex = Should.Throw<MigrationValidationException>(Migrate);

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
        Apply("0.1.0_First_DDL.sql");
        Apply("0.1.1_Fix_DDL.sql");
        Apply("1.0.0_Add-feature.sql");
        Apply("1.0.0.1_fix-feature.sql"); // 0.1.8_First_DDL.sql stays pending

        // act
        var ex = Should.Throw<MigrationValidationException>(Migrate);

        // assert
        var error = ex.Errors.ShouldHaveSingleItem();
        error.Script.ShouldBe("0.1.8_First_DDL.sql");
        error.Kind.ShouldBe(ValidationErrorKind.VersionBelowLatest);
    }

    [Fact]
    public void When_several_validation_errors_occur_Then_all_of_them_are_reported()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_First_DDL.sql", hash: "not-the-real-hash");
        InsertJournal("0.0.1_Removed.sql", "some-hash");
        Apply("1.0.0_Add-feature.sql"); // 0.1.1 and 0.1.8 stay pending with a lower version

        // act
        var ex = Should.Throw<MigrationValidationException>(Migrate);

        // assert
        ex.Errors.Select(e => (e.Script, e.Kind))
          .ShouldBe(
              [
                  ("0.1.0_First_DDL.sql", ValidationErrorKind.HashMismatch),
                  ("0.0.1_Removed.sql", ValidationErrorKind.MissingResource),
                  ("0.1.1_Fix_DDL.sql", ValidationErrorKind.VersionBelowLatest),
                  ("0.1.8_First_DDL.sql", ValidationErrorKind.VersionBelowLatest)
              ],
              ignoreOrder: true
          );
    }

    [Fact]
    public void When_validation_fails_Then_journal_is_left_untouched()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_First_DDL.sql", hash: "not-the-real-hash");

        // act
        Should.Throw<MigrationValidationException>(Migrate);

        // assert
        JournalCount().ShouldBe(1);
    }

    #endregion
}