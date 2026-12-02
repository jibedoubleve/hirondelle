using Hirondelle.Extensions;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Extensions;

public class VersionExtensionsTests
{
    #region Methods

    [Fact]
    public void When_version_has_two_components_Then_build_and_revision_are_zero()
    {
        // arrange & act
        var version = new Version(2, 10).Normalize();

        // assert
        version.ShouldBe(new Version(2, 10, 0, 0));
    }

    [Fact]
    public void When_version_has_three_components_Then_revision_is_zero()
    {
        // arrange & act
        var version = new Version(2, 10, 1).Normalize();

        // assert
        version.ShouldBe(new Version(2, 10, 1, 0));
    }

    [Fact]
    public void When_version_is_complete_Then_it_is_unchanged()
    {
        // arrange & act
        var version = new Version(1, 2, 3, 4).Normalize();

        // assert
        version.ShouldBe(new Version(1, 2, 3, 4));
    }

    [Theory]
    [InlineData("2.10", "2.10.0")]
    [InlineData("2.10", "2.10.0.0")]
    [InlineData("2.10.0", "2.10.0.0")]
    public void When_two_versions_differ_only_by_missing_components_Then_normalized_versions_are_equal(
        string left, string right)
    {
        // arrange & act
        var normalizedLeft = Version.Parse(left).Normalize();
        var normalizedRight = Version.Parse(right).Normalize();

        // assert
        normalizedLeft.ShouldBe(normalizedRight);
    }

    #endregion
}
