using System.Data;
using Hirondelle.Engine;
using Hirondelle.Journal;
using Hirondelle.Scripts;
using Hirondelle.Tests.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Engine;

public class MigrationEngineTests
{
    #region Fields

    private const string ConnectionString = "Data Source=:memory:";

    #endregion

    #region Methods

    private static SqliteConnection CreateOpenedConnection()
    {
        var cnn = new SqliteConnection(ConnectionString);
        cnn.Open();
        return cnn;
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

    private static bool HasMigrationTables(SqliteConnection connection)
    {
        const string sql = """
                           select count(*)
                           from sqlite_master
                           where
                              type = 'table'
                              and name = '__migration_history'
                           """;
        return (long)ExecuteScalar(connection, sql)! == 1;
    }

    private static void InsertJournal(SqliteConnection connection, string script, string hash)
    {
        const string sql = "dummy sql";
        using var command = connection.CreateCommand();
        command.CommandText =
            "insert into __migration_history (script, sha256, content) values (@script, @sha256, @sql)";
        command.Parameters.AddWithValue("@script", script);
        command.Parameters.AddWithValue("@sha256", hash);
        command.Parameters.AddWithValue("@sql", sql);
        command.ExecuteNonQuery();
    }

    [Fact]
    public void When_a_row_is_inserted_without_date_Then_executed_at_is_set()
    {
        // arrange
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        // act
        ExecuteNonQuery(connection,
            """
            insert into __migration_history (script, sha256, content) 
            values ('0.1.0_Init.sql', '1', 'dummy sql')
            """);

        // assert
        var executedAt = ExecuteScalar(connection, "select applied_at from __migration_history") as string;
        executedAt.ShouldNotBeNullOrWhiteSpace();
        executedAt.ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");
    }

    [Fact]
    public void When_called_twice_Then_no_exception_is_thrown()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        // act
        var ensure = engine.EnsureMigrationHistoryTable;

        // assert
        ensure.ShouldNotThrow();
        HasMigrationTables(connection).ShouldBeTrue();
    }

    [Fact]
    public void When_connection_is_already_open_Then_table_is_created_on_it()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        // An in-memory database lives with its connection: the table is only visible if the same one was used.
        connection.State.ShouldBe(ConnectionState.Open);
        HasMigrationTables(connection).ShouldBeTrue();
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_connection_is_open_Then_it_is_left_open(Provider provider)
    {
        // arrange
        using var connection = provider.CreateConnection(ProviderExtensions.InMemory);
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        connection.State.ShouldBe(ConnectionState.Open);

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        connection.State.ShouldBe(ConnectionState.Open);
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite, "")]
    [InlineData(Provider.MicrosoftDataSqlite, "create table dummy(id integer)")]
    [InlineData(Provider.MicrosoftDataSqlite,
        """
        /*
        * Update Views [Fix for #95]
        * ----
        * This script is empty only for incrementing the version. Views will be recreated on each update
        */
        """
    )]
    [InlineData(Provider.SystemDataSQLite, "")]
    [InlineData(Provider.SystemDataSQLite, "create table dummy(id integer)")]
    [InlineData(Provider.SystemDataSQLite,
        """
        /*
        * Update Views [Fix for #95]
        * ----
        * This script is empty only for incrementing the version. Views will be recreated on each update
        */
        """
    )]
    public void When_executing_empty_script_Then_nothing_happens(Provider provider, string sql)
    {
        // arrange
        using var connection = provider.CreateConnection(ProviderExtensions.InMemory);
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        var script = new Script("0.4.0.sql", sql);

        // act
        var sut = () => engine.ExecuteScript(script);

        // assert
        sut.ShouldNotThrow();
    }

    [Theory]
    [InlineData(Provider.MicrosoftDataSqlite)]
    [InlineData(Provider.SystemDataSQLite)]
    public void When_executing_null_script_Then_ArgumentNullException_is_thrown(Provider provider)
    {
        // arrange
        using var connection = provider.CreateConnection(ProviderExtensions.InMemory);
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();


        // act
        var sut = () => new Script("0.4.0.sql", null!);

        // assert
        sut.ShouldThrow<ArgumentNullException>();
    }

    [Fact]
    public void When_journal_contains_one_entry_Then_it_is_returned_with_its_hash()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        var script = new Script("0.1.0_Init.sql", "create table t (id integer);");
        InsertJournal(connection, "0.1.0_Init.sql", script.Hash);

        // act
        var journal = engine.ReadJournal();

        // assert
        journal.ShouldBe([new JournalEntry("0.1.0_Init.sql", script.Hash)]);
    }

    [Fact]
    public void When_journal_contains_several_entries_Then_all_are_returned()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();
        InsertJournal(connection, "0.1.0_Init.sql", "hash-1");
        InsertJournal(connection, "0.2.0_Users.sql", "hash-2");
        InsertJournal(connection, "0.2.0.1_Fix.sql", "hash-3");

        // act
        var journal = engine.ReadJournal();

        // assert
        journal.ShouldBe(
            [
                new JournalEntry("0.1.0_Init.sql", "hash-1"),
                new JournalEntry("0.2.0_Users.sql", "hash-2"),
                new JournalEntry("0.2.0.1_Fix.sql", "hash-3")
            ],
            true
        );
    }

    [Fact]
    public void When_journal_is_empty_Then_no_entry_is_returned()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        // act
        var journal = engine.ReadJournal();

        // assert
        journal.ShouldBeEmpty();
    }

    [Fact]
    public void When_no_table_in_the_database_Then_new_migration_table_is_created()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        HasMigrationTables(connection).ShouldBeTrue();
    }

    [Fact]
    public void When_same_script_is_inserted_twice_Then_exception_is_thrown()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();
        const string sql = """
                           insert into __migration_history (script, sha256, content) 
                           values ('0.1.0_Init.sql', '1', 'dummy sql')
                           """;
        ExecuteNonQuery(connection, sql);

        // act
        var insert = () => ExecuteNonQuery(connection, sql);

        // assert
        insert.ShouldThrow<SqliteException>();
    }

    [Fact]
    public void When_script_is_inserted_without_content_Then_exception_is_thrown()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        // act
        var insert = () =>
            ExecuteNonQuery(
                connection,
                "insert into __migration_history (script, sha256) values ('0.1.0_Init.sql', '1')"
            );

        // assert
        // SQLITE_CONSTRAINT_NOTNULL (1299): the failure comes from the 'not null' constraint, not from another one.
        insert.ShouldThrow<SqliteException>()
              .SqliteExtendedErrorCode.ShouldBe(1299);
    }

    [Fact]
    public void When_script_is_inserted_without_hash_Then_exception_is_thrown()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();

        // act
        var insert = () =>
            ExecuteNonQuery(
                connection,
                "insert into __migration_history (script, content) values ('0.1.0_Init.sql', 'dummy sql')"
            );

        // assert
        // SQLITE_CONSTRAINT_NOTNULL (1299): the failure comes from the 'not null' constraint, not from another one.
        insert.ShouldThrow<SqliteException>()
              .SqliteExtendedErrorCode.ShouldBe(1299);
    }

    [Fact]
    public void When_table_already_contains_rows_Then_rows_are_preserved()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());
        engine.EnsureMigrationHistoryTable();
        ExecuteNonQuery(connection,
            """
            insert into __migration_history (script, sha256, content)
            values ('0.1.0_Init.sql', '1', 'dummy sql')
            """);

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        ExecuteScalar(connection, "select script from __migration_history")
            .ShouldBe("0.1.0_Init.sql");
    }

    [Fact]
    public void When_table_already_in_the_database_Then_existing_table_is_kept()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());

        ExecuteNonQuery(connection, "create table __migration_history (id integer primary key)");

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        HasMigrationTables(connection).ShouldBeTrue();
        // The original table has an 'id' column the created one does not have: it was not recreated.
        ExecuteScalar(connection, "select count(*) from pragma_table_info('__migration_history') where name = 'id'")
            .ShouldBe(1L);
    }

    [Fact]
    public void When_table_is_created_Then_it_has_the_expected_columns()
    {
        // arrange
        using var connection = CreateOpenedConnection();
        var engine = new MigrationEngine(connection, Substitute.For<ILoggerFactory>());

        // act
        engine.EnsureMigrationHistoryTable();

        // assert
        using var command = connection.CreateCommand();
        command.CommandText = "select name, pk from pragma_table_info('__migration_history') order by cid";
        using var reader = command.ExecuteReader();
        var columns = new List<(string Name, long Pk)>();
        while (reader.Read()) columns.Add((reader.GetString(0), reader.GetInt64(1)));

        columns.Select(c => c.Name).ShouldBe(["script", "sha256", "content", "applied_at"]);
        columns.Single(c => c.Pk == 1).Name.ShouldBe("script");
    }

    #endregion
}