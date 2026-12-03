using Hirondelle.Engine;
using Microsoft.Data.Sqlite;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Engine;

public sealed class IntegrityCheckerTests : IDisposable
{
    #region Fields

    // Foreign keys off: the orphans of the tests can be inserted
    private const string Schema = """
                                  pragma foreign_keys = off;
                                  create table alias (id integer primary key, name text);
                                  create table alias_usage (
                                      id       integer primary key,
                                      id_alias integer references alias (id) on delete cascade
                                  );
                                  insert into alias (id, name) values (1, 'home');
                                  """;

    private readonly SqliteConnection _connection;
    private readonly IntegrityChecker _checker;

    #endregion

    #region Constructors

    public IntegrityCheckerTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        _checker = new IntegrityChecker(_connection);
    }

    #endregion

    #region Methods

    private void ExecuteNonQuery(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static ForeignKeyViolation Orphan(string value) => new("alias_usage",
        "alias",
        "id_alias",
        value);

    public void Dispose() => _connection.Dispose();

    #endregion

    #region Check

    [Fact]
    public void When_database_has_no_violation_Then_nothing_is_returned()
    {
        // arrange
        ExecuteNonQuery(Schema);
        ExecuteNonQuery("insert into alias_usage (id_alias) values (1)");

        // act
        var violations = _checker.GetViolations();

        // assert
        violations.ShouldBeEmpty();
    }

    [Fact]
    public void When_database_has_no_foreign_key_Then_nothing_is_returned()
    {
        // arrange
        ExecuteNonQuery("create table users (id integer primary key)");

        // act
        var violations = _checker.GetViolations();

        // assert
        violations.ShouldBeEmpty();
    }

    [Fact]
    public void When_rows_are_orphans_Then_one_violation_is_returned_per_row()
    {
        // arrange
        ExecuteNonQuery(Schema);
        ExecuteNonQuery("insert into alias_usage (id_alias) values (1), (37), (37), (40)");

        // act
        var violations = _checker.GetViolations();

        // assert: the valid row is ignored, the duplicated value is reported twice
        violations.ShouldBe([Orphan("37"), Orphan("37"), Orphan("40")], ignoreOrder: true);
    }

    [Fact]
    public void When_orphan_value_is_text_Then_it_is_quoted()
    {
        // arrange
        ExecuteNonQuery(Schema);
        ExecuteNonQuery("insert into alias_usage (id_alias) values ('zz')");

        // act
        var violations = _checker.GetViolations();

        // assert
        violations.ShouldBe([Orphan("'zz'")]);
    }

    [Fact]
    public void When_foreign_key_is_composite_Then_one_violation_lists_every_column_in_order()
    {
        // arrange
        ExecuteNonQuery("""
                        pragma foreign_keys = off;
                        create table parent (a text, b integer, primary key (a, b));
                        create table child (
                            id integer primary key,
                            y  integer,
                            x  text,
                            foreign key (x, y) references parent (a, b)
                        );
                        insert into child (x, y) values ('k', 1);
                        """);

        // act
        var violations = _checker.GetViolations();

        // assert: columns follow the foreign key declaration, not the table one
        violations.ShouldBe([
            new ForeignKeyViolation("child",
                "parent",
                "x, y",
                "'k', 1")
        ]);
    }

    [Fact]
    public void When_table_is_without_rowid_Then_values_are_unknown()
    {
        // arrange
        ExecuteNonQuery("""
                        pragma foreign_keys = off;
                        create table parent (a text, b integer, primary key (a, b));
                        create table child (
                            x text,
                            y integer,
                            primary key (x, y),
                            foreign key (x, y) references parent (a, b)
                        ) without rowid;
                        insert into child (x, y) values ('k', 1), ('k', 2);
                        """);

        // act
        var violations = _checker.GetViolations();

        // assert: one violation per row, even with a composite key
        violations.ShouldBe([
            new ForeignKeyViolation("child",
                "parent",
                "x, y",
                "?"),
            new ForeignKeyViolation("child",
                "parent",
                "x, y",
                "?")
        ]);
    }

    [Fact]
    public void When_names_need_escaping_Then_values_are_read()
    {
        // arrange
        // Four quotes: the escaped table name contains three
        ExecuteNonQuery(""""
                        pragma foreign_keys = off;
                        create table alias (id integer primary key);
                        create table "usage ""v2""" (id integer primary key, "alias id" integer references alias (id));
                        insert into "usage ""v2""" ("alias id") values (37);
                        """");

        // act
        var violations = _checker.GetViolations();

        // assert
        violations.ShouldBe([
            new ForeignKeyViolation("usage \"v2\"",
                "alias",
                "alias id",
                "37")
        ]);
    }

    [Fact]
    public void When_more_orphans_than_a_chunk_Then_every_one_is_returned()
    {
        // arrange: 1200 orphans, read in several 'rowid in (...)' queries
        ExecuteNonQuery(Schema);
        ExecuteNonQuery("""
                        with recursive n(i) as (select 1 union all select i + 1 from n where i < 1200)
                        insert into alias_usage (id_alias) select 1000 + i from n;
                        """);

        // act
        var violations = _checker.GetViolations();

        // assert
        violations.Count.ShouldBe(1200);
        violations.Select(v => v.Values).Distinct().Count().ShouldBe(1200);
    }

    [Fact]
    public void When_violation_is_in_a_pending_transaction_Then_it_is_returned()
    {
        // arrange
        ExecuteNonQuery(Schema);
        using var tx = _connection.BeginTransaction();
        using var command = _connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "insert into alias_usage (id_alias) values (37)";
        command.ExecuteNonQuery();

        // act
        var violations = _checker.GetViolations(tx);

        // assert
        violations.ShouldBe([Orphan("37")]);
    }

    [Fact]
    public void When_foreign_key_references_a_non_unique_column_Then_exception_is_thrown()
    {
        // arrange
        ExecuteNonQuery("""
                        pragma foreign_keys = off;
                        create table parent (code text);
                        create table child (code text references parent (code));
                        insert into child (code) values ('a');
                        """);

        // act
        var act = () => _checker.GetViolations();

        // assert
        act.ShouldThrow<SqliteException>().Message.ShouldContain("foreign key mismatch");
    }

    [Fact]
    public void When_table_is_rebuilt_Then_no_new_violation_is_found()
    {
        // arrange
        ExecuteNonQuery(Schema);
        ExecuteNonQuery("insert into alias_usage (id, id_alias) values (1, 37), (2, 40)");
        var before = _checker.GetViolations();

        // act: the copy gives new rowids to the orphans
        ExecuteNonQuery("""
                        create table usage_new (
                            id       integer primary key,
                            id_alias integer references alias (id) on delete cascade
                        );
                        insert into usage_new (id, id_alias) select id + 100, id_alias from alias_usage;
                        drop table alias_usage;
                        alter table usage_new rename to alias_usage;
                        """);
        var after = _checker.GetViolations();

        // assert
        IntegrityChecker.DiffViolations(before, after).ShouldBeEmpty();
    }

    #endregion

    #region FindNew

    [Fact]
    public void When_violations_are_the_same_Then_nothing_is_new()
    {
        // arrange
        ForeignKeyViolation[] violations = [Orphan("37"), Orphan("40")];

        // act
        var added = IntegrityChecker.DiffViolations(violations, [.. violations]);

        // assert
        added.ShouldBeEmpty();
    }

    [Fact]
    public void When_a_violation_is_fixed_Then_nothing_is_new()
    {
        // act
        var added = IntegrityChecker.DiffViolations([Orphan("37"), Orphan("40")], [Orphan("40")]);

        // assert
        added.ShouldBeEmpty();
    }

    [Fact]
    public void When_a_violation_appears_Then_it_is_new()
    {
        // act
        var added = IntegrityChecker.DiffViolations([Orphan("37")], [Orphan("37"), Orphan("99")]);

        // assert
        added.ShouldBe([Orphan("99")]);
    }

    [Fact]
    public void When_an_existing_violation_is_duplicated_Then_the_extra_one_is_new()
    {
        // act
        var added = IntegrityChecker.DiffViolations([Orphan("37")], [Orphan("37"), Orphan("37")]);

        // assert
        added.ShouldBe([Orphan("37")]);
    }

    [Fact]
    public void When_a_violation_is_fixed_and_another_one_appears_on_the_same_key_Then_it_is_new()
    {
        // act: same count before and after, a counter would miss it
        var added = IntegrityChecker.DiffViolations([Orphan("37")], [Orphan("99")]);

        // assert
        added.ShouldBe([Orphan("99")]);
    }

    [Fact]
    public void When_database_had_no_violation_Then_every_violation_is_new()
    {
        // act
        var added = IntegrityChecker.DiffViolations([], [Orphan("37")]);

        // assert
        added.ShouldBe([Orphan("37")]);
    }

    #endregion
}