using Hirondelle.Scripts;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Scripts;

public class ScriptTests
{
    #region Methods

    [Theory]
    [InlineData("  SELECT 1;")]
    [InlineData("SELECT 1;  ")]
    [InlineData("\n\nSELECT 1;\n")]
    [InlineData("\t SELECT 1; \r\n")]
    public void When_sql_differs_only_by_leading_or_trailing_whitespace_Then_hash_is_the_same(string sql)
    {
        // arrange
        var info = ScriptInfo.Parse("1.0.0_test.sql");

        // act
        var reference = new Script(info, "SELECT 1;");
        var script = new Script(info, sql);

        // assert
        script.Hash.ShouldBe(reference.Hash);
    }

    [Theory]
    [InlineData("  Not empty")]
    [InlineData("Not empty  ")]
    [InlineData("\n\nNot empty\n")]
    [InlineData("\t Not empty \r\n")]
    public void When_a_script_has_leading_or_trailing_white_characters_Then_they_are_removed(string sql)
    {
        // arrange
        var info = ScriptInfo.Parse("1.0.0_test.sql");

        // act
        var script = new Script(info, sql);

        // assert
        script.Sql.ShouldBe("Not empty");
    }

    [Fact]
    public void When_sql_differs_only_by_line_endings_Then_hash_is_the_same()
    {
        // arrange
        var info = ScriptInfo.Parse("1.0.0_test.sql");

        // act
        var lf = new Script(info, "SELECT 1;\nSELECT 2;");
        var crlf = new Script(info, "SELECT 1;\r\nSELECT 2;");

        // assert
        crlf.Hash.ShouldBe(lf.Hash);
    }

    [Fact]
    public void When_sql_content_differs_Then_hash_is_different()
    {
        // arrange
        var info = ScriptInfo.Parse("1.0.0_test.sql");

        // act
        var first = new Script(info, "SELECT 1;");
        var second = new Script(info, "SELECT 2;");

        // assert
        second.Hash.ShouldNotBe(first.Hash);
    }

    [Fact]
    public void When_computing_hash_Then_it_is_the_lowercase_hex_sha256_of_the_sql()
    {
        // arrange
        var info = ScriptInfo.Parse("1.0.0_test.sql");

        // act
        var script = new Script(info, "SELECT 1;");

        // assert
        script.Hash.ShouldBe("17db4fd369edb9244b9f91d9aeed145c3d04ad8ba6e95d06247f07a63527d11a");
    }

    #endregion
}