using System.Data;
using System.Reflection;
using Hirondelle.Engine;
using Hirondelle.Tests.Utils;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Engine;

/// <summary>
///     Runs the migration tests on the scripts embedded in this assembly.
///     <c>Baseline</c> only reads embedded scripts: its tests live here.
/// </summary>
public sealed class AssemblySqliteMigratorTests : SqliteMigratorTests
{
    #region Methods

    private protected override IEnumerable<string> Migrate(SqliteMigrator migrator, IDbConnection connection, string fixture)
        => migrator.Migrate(connection, Assembly.GetExecutingAssembly(), Prefix(fixture));

    private IEnumerable<string> Baseline(string version, string fixture = Executable) =>
        _migrator.Baseline(_connection,
            Assembly.GetExecutingAssembly(),
            Version.Parse(version),
            Prefix(fixture));

    #endregion

    #region Baseline

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_baselining_Then_scripts_up_to_the_version_are_written_in_the_journal(Provider provider)
    {
        // arrange
        Use(provider);

        // act
        Baseline("0.2.0");

        // assert
        ReadJournal().Select(r => r.Script)
                     .ShouldBe(["0.1.0_create_users.sql", "0.2.0_add_email.sql"], ignoreOrder: true);
    }

    [Fact]
    public void When_baselining_Then_no_script_is_executed()
    {
        // arrange & act
        Baseline("1.0.0");

        // assert: 0.1.0 would have created 'users'
        TableExists("users").ShouldBeFalse();
    }

    [Fact]
    public void When_baselining_Then_journal_holds_file_name_hash_and_content()
    {
        // arrange
        var expected = Scripts(Executable).Select(s => (s.Info.FileName, s.Hash, s.Sql));

        // act
        Baseline("1.0.0");

        // assert
        ReadJournal().ShouldBe(expected, ignoreOrder: true);
    }

    [Fact]
    public void When_baselining_Then_recorded_scripts_are_returned_in_version_order()
    {
        // arrange & act
        var recorded = Baseline("1.0.0");

        // assert
        recorded.ShouldBe(["0.1.0_create_users.sql", "0.2.0_add_email.sql", "1.0.0_seed_users.sql"]);
    }

    [Fact]
    public void When_baselining_Then_returned_scripts_match_the_journal()
    {
        // arrange & act
        var recorded = Baseline("0.2.0");

        // assert
        recorded.ShouldBe(ReadJournal().Select(r => r.Script), ignoreOrder: true);
    }

    [Fact]
    public void When_database_is_new_Then_baseline_creates_the_history_table()
    {
        // arrange & act
        Baseline("0.1.0");

        // assert
        TableExists("__migration_history").ShouldBeTrue();
    }

    [Theory]
    [InlineData("0.2")]
    [InlineData("0.2.0")]
    [InlineData("0.2.0.0")]
    public void When_version_has_fewer_components_Then_it_matches_the_script_version(string version)
    {
        // arrange & act
        var recorded = Baseline(version);

        // assert
        recorded.ShouldBe(["0.1.0_create_users.sql", "0.2.0_add_email.sql"]);
    }

    [Fact]
    public void When_version_is_above_the_latest_script_Then_every_script_is_recorded()
    {
        // arrange & act
        Baseline("9.0");

        // assert
        JournalCount().ShouldBe(3);
    }

    [Fact]
    public void When_version_is_below_the_first_script_Then_nothing_is_recorded()
    {
        // arrange & act
        var recorded = Baseline("0.0.1");

        // assert
        recorded.ShouldBeEmpty();
    }

    [Fact]
    public void When_version_is_below_the_first_script_Then_a_warning_is_logged()
    {
        // arrange
        var logger = new FakeLogger();
        var migrator = new SqliteMigrator(logger.AsFactory());

        // act
        migrator.Baseline(_connection,
            Assembly.GetExecutingAssembly(),
            new Version(0, 0, 1),
            Prefix(Executable));

        // assert
        logger.Warnings().ShouldHaveSingleItem().ShouldContain("nothing to baseline");
    }

    [Fact]
    public void When_journal_is_not_empty_Then_baseline_throws()
    {
        // arrange
        Migrate();

        // act
        var act = () => Baseline("1.0.0");

        // assert
        act.ShouldThrow<MigrationException>();
    }

    [Fact]
    public void When_journal_is_not_empty_Then_nothing_is_recorded()
    {
        // arrange
        EnsureTable();
        Apply("0.1.0_create_users.sql");

        // act
        Should.Throw<MigrationException>(() => Baseline("1.0.0"));

        // assert
        ReadJournal().Select(r => r.Script).ShouldBe(["0.1.0_create_users.sql"]);
    }

    [Fact]
    public void When_a_script_name_is_invalid_Then_baseline_throws()
    {
        // arrange & act
        var act = () => Baseline("9.0", "Invalid");

        // assert
        act.ShouldThrow<MigrationException>().Message.ShouldContain("0.X.1_Fix_DDL.sql");
    }

    [Fact]
    public void When_two_scripts_share_a_version_Then_baseline_throws()
    {
        // arrange & act
        var act = () => Baseline("9.0", "Duplicate");

        // assert
        act.ShouldThrow<MigrationException>().Message.ShouldContain("same version");
    }

    [Fact]
    public void When_no_script_is_found_Then_baseline_throws()
    {
        // arrange & act
        var act = () => Baseline("9.0", "DoesNotExist");

        // assert
        act.ShouldThrow<MigrationException>().Message.ShouldContain("No migration script found");
    }

    [Fact]
    public void When_a_script_is_invalid_Then_baseline_records_nothing()
    {
        // arrange & act
        Should.Throw<MigrationException>(() => Baseline("9.0", "Invalid"));

        // assert: the database was not touched
        TableExists("__migration_history").ShouldBeFalse();
    }

    [Fact]
    public void When_migrating_after_a_baseline_Then_only_following_scripts_are_executed()
    {
        // arrange: the schema of 0.2.0, as another tool left it
        ExecuteNonQuery("create table users (id integer primary key, name text not null, email text);");
        Baseline("0.2.0");

        // act
        var applied = Migrate();

        // assert
        applied.ShouldBe(["1.0.0_seed_users.sql"]);
        ExecuteScalar("select name from users").ShouldBe("alice");
    }

    [Fact]
    public void When_migrating_after_a_baseline_Then_validation_passes()
    {
        // arrange
        Baseline("1.0.0");

        // act
        var act = () => Migrate();

        // assert
        act.ShouldNotThrow().ShouldBeEmpty();
    }

    [Fact]
    public void When_connection_is_open_Then_baseline_leaves_it_open()
    {
        // arrange & act
        Baseline("1.0.0");

        // assert
        _connection.State.ShouldBe(ConnectionState.Open);
    }

    [Fact]
    public void When_connection_is_closed_Then_baseline_leaves_it_closed()
    {
        // arrange
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={ProviderExtensions.InMemory}");

        // act
        var recorded = _migrator.Baseline(connection,
            Assembly.GetExecutingAssembly(),
            new Version(1, 0),
            Prefix(Executable));

        // assert
        recorded.Count().ShouldBe(3);
        connection.State.ShouldBe(ConnectionState.Closed);
    }

    #endregion
}
