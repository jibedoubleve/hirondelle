using Hirondelle.Journal;
using Hirondelle.Scripts;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Journal;

public class JournalValidatorTests
{
    #region Methods

    private static JournalEntry Applied(Script script) => new(script.Info.FileName, script.Hash);

    [Fact]
    public void When_applied_script_has_a_different_hash_Then_a_hash_mismatch_is_returned()
    {
        // arrange
        var applied = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var modified = new Script("0.1.0_Init.sql", "create table t (id integer, name text);");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([modified]);

        // assert
        var error = errors.ShouldHaveSingleItem();
        error.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(ValidationErrorKind.HashMismatch),
            e => e.Script.ShouldBe("0.1.0_Init.sql")
        );
    }

    [Fact]
    public void When_applied_script_has_the_same_hash_Then_no_error_is_returned()
    {
        // arrange
        var script = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var validator = new JournalValidator([Applied(script)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([script]);

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_applied_script_is_missing_from_resources_Then_a_missing_resource_is_returned()
    {
        // arrange
        var script = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator(
            [
                new JournalEntry("0.1.0_Init.sql", "a-hash-of-a-script-no-longer-embedded"),
                Applied(script)
            ],
            Substitute.For<ILoggerFactory>()
        );

        // act
        var errors = validator.Validate([script]);

        // assert
        var error = errors.ShouldHaveSingleItem();
        error.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(ValidationErrorKind.MissingResource),
            e => e.Script.ShouldBe("0.1.0_Init.sql")
        );
    }

    [Fact]
    public void When_applied_script_is_renamed_Then_a_missing_resource_is_returned_for_its_old_name()
    {
        // arrange
        const string sql = "create table t (id integer);";
        var original = new Script("0.1.0_Init.sql", sql);
        var renamed = new Script("0.1.0_Initial.sql", sql);
        var validator = new JournalValidator([Applied(original)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([renamed]);

        // assert
        // Same content under a new name: the old name is missing, not modified.
        var error = errors.ShouldHaveSingleItem();
        error.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(ValidationErrorKind.MissingResource),
            e => e.Script.ShouldBe("0.1.0_Init.sql")
        );
    }

    [Fact]
    public void When_applied_scripts_have_a_lower_version_than_the_latest_applied_Then_no_error_is_returned()
    {
        // arrange
        var first = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var second = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var latest = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var validator = new JournalValidator(
            [Applied(first), Applied(second), Applied(latest)],
            Substitute.For<ILoggerFactory>()
        );

        // act
        var errors = validator.Validate([first, second, latest]);

        // assert
        // Only pending scripts are compared with the latest applied version.
        errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0.2.0.sql", "0.2.0.1.sql", false)]
    [InlineData("0.2.0.1.sql", "0.2.0.sql", true)]
    [InlineData("0.2.0.1.sql", "0.2.0.2.sql", false)]
    [InlineData("0.9.0.sql", "0.10.0.sql", false)]
    [InlineData("0.10.0.sql", "0.9.0.sql", true)]
    public void When_comparing_pending_version_with_latest_applied_Then_versions_are_compared_numerically(
        string appliedName, string pendingName, bool isError)
    {
        // arrange
        var applied = new Script(appliedName, "select 1;");
        var pending = new Script(pendingName, "select 2;");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([applied, pending]);

        // assert
        if (isError)
        {
            var error = errors.ShouldHaveSingleItem();
            error.ShouldSatisfyAllConditions(
                e => e.Kind.ShouldBe(ValidationErrorKind.VersionBelowLatest),
                e => e.Script.ShouldBe(pendingName)
            );
        }
        else { errors.ShouldBeEmpty(); }
    }

    [Fact]
    public void When_journal_is_empty_Then_no_error_is_returned()
    {
        // arrange
        var validator = new JournalValidator([], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate(
            [
                new Script("0.1.0_Init.sql", "create table t (id integer);"),
                new Script("0.2.0.sql", "create table users (id integer);")
            ]
        );

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_latest_applied_script_is_not_the_last_journal_entry_Then_the_highest_version_is_used()
    {
        // arrange
        var latest = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var older = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var pending = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator([Applied(latest), Applied(older)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([latest, older, pending]);

        // assert
        var error = errors.ShouldHaveSingleItem();
        error.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(ValidationErrorKind.VersionBelowLatest),
            e => e.Script.ShouldBe("0.2.0_Users.sql")
        );
    }

    [Fact]
    public void When_no_script_is_embedded_Then_every_applied_script_is_missing()
    {
        // arrange
        var validator = new JournalValidator(
            [
                new JournalEntry("0.1.0_Init.sql", "hash-1"),
                new JournalEntry("0.2.0.sql", "hash-2")
            ],
            Substitute.For<ILoggerFactory>()
        );

        // act
        var errors = validator.Validate([]);

        // assert
        errors.ShouldAllBe(e => e.Kind == ValidationErrorKind.MissingResource);
        errors.Select(e => e.Script)
              .ShouldBe(["0.1.0_Init.sql", "0.2.0.sql"], true);
    }

    [Fact]
    public void When_one_script_is_missing_and_another_is_modified_Then_both_errors_are_returned()
    {
        // arrange
        var applied = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var modified = new Script("0.2.0_Users.sql", "create table users (id integer, name text);");
        var validator = new JournalValidator(
            [
                new JournalEntry("0.1.0_Init.sql", "hash-1"),
                Applied(applied)
            ],
            Substitute.For<ILoggerFactory>()
        );

        // act
        var errors = validator.Validate([modified]);

        // assert
        errors.Select(e => (e.Script, e.Kind))
              .ShouldBe(
                  [
                      ("0.1.0_Init.sql", ValidationErrorKind.MissingResource),
                      ("0.2.0_Users.sql", ValidationErrorKind.HashMismatch)
                  ],
                  true
              );
    }

    [Fact]
    public void When_pending_script_has_a_higher_version_than_the_latest_applied_Then_no_error_is_returned()
    {
        // arrange
        var applied = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var pending = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([applied, pending]);

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_pending_script_has_a_lower_version_than_the_latest_applied_Then_a_version_error_is_returned()
    {
        // arrange
        var applied = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var pending = new Script("0.1.5_Fix.sql", "create table fix (id integer);");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([applied, pending]);

        // assert
        var error = errors.ShouldHaveSingleItem();
        error.ShouldSatisfyAllConditions(
            e => e.Kind.ShouldBe(ValidationErrorKind.VersionBelowLatest),
            e => e.Script.ShouldBe("0.1.5_Fix.sql")
        );
    }

    [Fact]
    public void When_script_is_loaded_from_a_folder_Then_it_is_matched_by_its_file_name()
    {
        // arrange
        var applied = new Script(@"Migrations\Users\0.1.0_Init.sql", "create table t (id integer);");
        var modified = new Script(@"Migrations\Users\0.1.0_Init.sql", "create table t (id integer, name text);");
        var validator = new JournalValidator([new JournalEntry("0.1.0_Init.sql", applied.Hash)],
            Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([modified]);

        // assert
        errors.ShouldHaveSingleItem()
              .Script.ShouldBe("0.1.0_Init.sql");
    }

    [Fact]
    public void When_script_is_not_applied_yet_Then_no_hash_mismatch_is_returned()
    {
        // arrange
        var applied = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var pending = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate([applied, pending]);

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_several_applied_scripts_are_missing_from_resources_Then_all_are_returned()
    {
        // arrange
        var present = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var validator = new JournalValidator(
            [
                new JournalEntry("0.1.0_Init.sql", "hash-1"),
                new JournalEntry("0.2.0_Users.sql", "hash-2"),
                Applied(present)
            ],
            Substitute.For<ILoggerFactory>()
        );

        // act
        var errors = validator.Validate([present]);

        // assert
        errors.ShouldAllBe(e => e.Kind == ValidationErrorKind.MissingResource);
        errors.Select(e => e.Script)
              .ShouldBe(["0.1.0_Init.sql", "0.2.0_Users.sql"], true);
    }

    [Fact]
    public void When_several_applied_scripts_are_modified_Then_all_mismatches_are_returned()
    {
        // arrange
        var first = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var second = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var unchanged = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var validator = new JournalValidator([Applied(first), Applied(second), Applied(unchanged)],
            Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate(
            [
                new Script("0.1.0_Init.sql", "create table t (id integer, name text);"),
                new Script("0.2.0_Users.sql", "create table users (id integer, name text);"),
                unchanged
            ]
        );

        // assert
        errors.ShouldAllBe(e => e.Kind == ValidationErrorKind.HashMismatch);
        errors.Select(e => e.Script)
              .ShouldBe(["0.1.0_Init.sql", "0.2.0_Users.sql"], true);
    }

    [Fact]
    public void When_several_pending_scripts_have_a_lower_version_Then_all_are_returned()
    {
        // arrange
        var applied = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var validator = new JournalValidator([Applied(applied)], Substitute.For<ILoggerFactory>());

        // act
        var errors = validator.Validate(
            [
                applied,
                new Script("0.1.5_Fix.sql", "select 1;"),
                new Script("0.2.5_Fix.sql", "select 2;"),
                new Script("0.4.0_Next.sql", "select 3;")
            ]
        );

        // assert
        errors.ShouldAllBe(e => e.Kind == ValidationErrorKind.VersionBelowLatest);
        errors.Select(e => e.Script)
              .ShouldBe(["0.1.5_Fix.sql", "0.2.5_Fix.sql"], true);
    }

    #endregion
}