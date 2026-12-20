using Hirondelle.Engine;
using Shouldly;
using Xunit;

namespace Hirondelle.Tests.Engine;

public sealed class ScriptFileProviderTests : IDisposable
{
    #region Fields

    // Deleted after each test: holds the directories a fixture cannot hold (git keeps no empty directory)
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("hirondelle-");

    #endregion

    #region Methods

    // The scripts copied in the test output
    private static DirectoryInfo Fixture(string fixture) =>
        new(Path.Combine(AppContext.BaseDirectory, "Migrations", fixture));

    public void Dispose() => _temp.Delete(recursive: true);

    [Fact]
    public void When_a_script_name_is_invalid_Then_exception_names_the_script()
    {
        // arrange & act
        var scripts = () => FileScriptProvider.Fetch(Fixture("Invalid"));

        // assert
        scripts.ShouldThrow<MigrationException>()
               .Message.ShouldContain("0.X.1_Fix_DDL.sql");
    }

    [Fact]
    public void When_fetching_files_Then_scripts_in_subdirectories_are_included()
    {
        // arrange & act
        var scripts = FileScriptProvider.Fetch(Fixture("Valid"));

        // assert
        scripts.Count.ShouldBe(5);
    }

    [Fact]
    public void When_fetching_files_Then_scripts_are_sorted_by_version_including_subdirectories()
    {
        // arrange & act
        var scripts = FileScriptProvider.Fetch(Fixture("Valid"));

        // assert
        scripts.Select(e => e.Info.Version.ToString())
               .ShouldBe(["0.1.0.0", "0.1.1.0", "0.1.8.0", "1.0.0.0", "1.0.0.1"]);
    }

    [Fact]
    public void When_directory_does_not_exist_Then_exception_is_thrown()
    {
        // arrange & act
        var scripts = () => FileScriptProvider.Fetch(Fixture("DoesNotExist"));

        // assert
        scripts.ShouldThrow<MigrationException>()
               .Message.ShouldContain("does not exist");
    }

    [Fact]
    public void When_directory_is_empty_Then_exception_is_thrown()
    {
        // arrange & act
        var scripts = () => FileScriptProvider.Fetch(_temp);

        // assert
        scripts.ShouldThrow<MigrationException>()
               .Message.ShouldContain("does not contain any .sql files");
    }

    [Fact]
    public void When_directory_holds_no_sql_file_Then_exception_is_thrown()
    {
        // arrange
        File.WriteAllText(Path.Combine(_temp.FullName, "readme.txt"), "not a script");

        // act
        var scripts = () => FileScriptProvider.Fetch(_temp);

        // assert
        scripts.ShouldThrow<MigrationException>()
               .Message.ShouldContain("does not contain any .sql files");
    }

    [Fact]
    public void When_same_version_in_different_subdirectories_Then_exception_is_thrown()
    {
        // arrange & act
        var scripts = () => FileScriptProvider.Fetch(Fixture("Duplicate"));

        // assert
        scripts.ShouldThrow<MigrationException>()
               .Message.ShouldContain("same version");
    }

    [Fact]
    public void When_extension_is_uppercase_Then_script_is_fetched()
    {
        // arrange & act
        var scripts = FileScriptProvider.Fetch(Fixture("Mixed"));

        // assert
        scripts.Select(e => e.Info.Name).ShouldContain("upper");
    }

    [Fact]
    public void When_file_is_not_a_sql_file_Then_it_is_ignored()
    {
        // arrange & act
        var scripts = FileScriptProvider.Fetch(Fixture("Mixed"));

        // assert
        scripts.Select(e => e.Info.Name)
               .ShouldBe(["lower", "upper"]);
    }

    #endregion
}
