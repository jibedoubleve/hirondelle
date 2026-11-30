using Hirondelle.Journal;
using Hirondelle.Scripts;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Journal;

public class JournalValidatorTests
{
    #region Methods

    private static JournalEntry Applied(Script script) => new(script.Info.FileName, script.Hash);

    [Fact]
    public void When_applied_script_has_the_same_hash_Then_no_error_is_returned()
    {
        // arrange
        var script = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var validator = new JournalValidator([Applied(script)]);

        // act
        var errors = validator.Validate([script]);

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_applied_script_has_a_different_hash_Then_a_hash_mismatch_is_returned()
    {
        // arrange
        var applied = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var modified = new Script("0.1.0_Init.sql", "create table t (id integer, name text);");
        var validator = new JournalValidator([Applied(applied)]);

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
    public void When_several_applied_scripts_are_modified_Then_all_mismatches_are_returned()
    {
        // arrange
        var first = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var second = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var unchanged = new Script("0.3.0_Roles.sql", "create table roles (id integer);");
        var validator = new JournalValidator([Applied(first), Applied(second), Applied(unchanged)]);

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
              .ShouldBe(["0.1.0_Init.sql", "0.2.0_Users.sql"], ignoreOrder: true);
    }

    [Fact]
    public void When_journal_is_empty_Then_no_error_is_returned()
    {
        // arrange
        var validator = new JournalValidator([]);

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
    public void When_script_is_not_applied_yet_Then_no_hash_mismatch_is_returned()
    {
        // arrange
        var applied = new Script("0.1.0_Init.sql", "create table t (id integer);");
        var pending = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator([Applied(applied)]);

        // act
        var errors = validator.Validate([applied, pending]);

        // assert
        errors.ShouldBeEmpty();
    }

    [Fact]
    public void When_applied_script_is_missing_from_resources_Then_no_hash_mismatch_is_returned()
    {
        // arrange
        var script = new Script("0.2.0_Users.sql", "create table users (id integer);");
        var validator = new JournalValidator(
            [
                new JournalEntry("0.1.0_Init.sql", "a-hash-of-a-script-no-longer-embedded"),
                Applied(script)
            ]
        );

        // act
        var errors = validator.Validate([script]);

        // assert
        // A missing resource is #11's concern: this test only guards against a false hash mismatch.
        errors.ShouldNotContain(e => e.Kind == ValidationErrorKind.HashMismatch);
    }

    [Fact]
    public void When_script_is_loaded_from_a_folder_Then_it_is_matched_by_its_file_name()
    {
        // arrange
        var applied = new Script(@"Migrations\Users\0.1.0_Init.sql", "create table t (id integer);");
        var modified = new Script(@"Migrations\Users\0.1.0_Init.sql", "create table t (id integer, name text);");
        var validator = new JournalValidator([new JournalEntry("0.1.0_Init.sql", applied.Hash)]);

        // act
        var errors = validator.Validate([modified]);

        // assert
        errors.ShouldHaveSingleItem()
              .Script.ShouldBe("0.1.0_Init.sql");
    }

    #endregion
}
