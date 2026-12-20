using Hirondelle.Cli.Commands;
using Hirondelle.Cli.Infrastructure;
using Hirondelle.Tests.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Spectre.Console.Cli.Testing;
using Xunit;

namespace Hirondelle.Tests.Cli;

/// <summary>
///     Runs the <c>hir create</c> command as the command line does: arguments parsing,
///     dependency injection and a database file on disk.
/// </summary>
public sealed class CreateCommandTests : IDisposable
{
    #region Fields

    // 0.1.0 creates 'users', 0.2.0 adds the 'email' column, 1.0.0 inserts one user
    private static readonly string ExecutableScripts =
        Path.Combine(AppContext.BaseDirectory, "Migrations", "Executable");

    // 0.1.0 creates 'users', 0.2.0 inserts a user then fails, 0.3.0 creates 'orders'
    private static readonly string FailingScripts = Path.Combine(AppContext.BaseDirectory, "Migrations", "Failing");

    private readonly string _directory = Directory.CreateTempSubdirectory("hirondelle-cli-").FullName;

    #endregion

    #region Properties

    private string Output => Path.Combine(_directory, "my.sqlite");

    #endregion

    #region Methods

    private static long ExecuteScalar(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False;Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    private static int Run(params string[] args)
    {
        var services = new ServiceCollection().AddLogging().AddHirondelle();
        var app = new CommandAppTester(new TypeRegistrar(services));
        app.Configure(config => config.AddCommand<CreateCommand>("create"));

        var result = app.Run(args);

        SqliteConnection.ClearAllPools(); // releases the file, so that the test can inspect or delete it
        return result.ExitCode;
    }

    private static bool TableExists(string path, string table) =>
        ExecuteScalar(path, $"select count(*) from sqlite_master where type = 'table' and name = '{table}'") == 1;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }

    [CiFact]
    public void When_a_script_fails_Then_command_fails_and_no_partial_database_is_left()
    {
        // act
        var exitCode = Run("create",
            "--output",
            Output,
            "--scripts",
            FailingScripts);

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldNotBe(0),
            () => File.Exists(Output).ShouldBeFalse()
        );
    }

    [CiFact]
    public void When_output_file_exists_with_overwrite_Then_it_is_replaced_by_the_new_database()
    {
        // arrange
        File.WriteAllText(Output, "not a database");

        // act
        var exitCode = Run("create",
            "--output",
            Output,
            "--scripts",
            ExecutableScripts,
            "--overwrite");

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldBe(0),
            () => ExecuteScalar(Output, "select count(*) from __migration_history").ShouldBe(3),
            () => TableExists(Output, "users").ShouldBeTrue()
        );
    }

    [CiFact]
    public void When_output_file_exists_without_overwrite_Then_command_fails_and_file_is_untouched()
    {
        // arrange
        const string content = "not a database";
        File.WriteAllText(Output, content);

        // act
        var exitCode = Run("create",
            "--output",
            Output,
            "--scripts",
            ExecutableScripts);

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldNotBe(0),
            () => File.ReadAllText(Output).ShouldBe(content)
        );
    }

    [CiFact]
    public void When_scripts_directory_does_not_exist_Then_command_fails_and_no_database_is_created()
    {
        // arrange
        var missing = Path.Combine(_directory, "does_not_exist");

        // act
        var exitCode = Run("create",
            "--output",
            Output,
            "--scripts",
            missing);

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldNotBe(0),
            () => File.Exists(Output).ShouldBeFalse()
        );
    }

    [CiFact]
    public void When_scripts_directory_is_valid_Then_database_is_created_with_every_script_applied()
    {
        // act
        var exitCode = Run("create",
            "--output",
            Output,
            "--scripts",
            ExecutableScripts);

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldBe(0),
            () => File.Exists(Output).ShouldBeTrue(),
            () => ExecuteScalar(Output, "select count(*) from __migration_history").ShouldBe(3),
            () => ExecuteScalar(Output, "select count(*) from users").ShouldBe(1)
        );
    }

    [CiFact]
    public void When_short_options_are_used_Then_database_is_created()
    {
        // act
        var exitCode = Run("create",
            "-o",
            Output,
            "-s",
            ExecutableScripts);

        // assert
        this.ShouldSatisfyAllConditions(
            () => exitCode.ShouldBe(0),
            () => ExecuteScalar(Output, "select count(*) from __migration_history").ShouldBe(3)
        );
    }

    #endregion
}