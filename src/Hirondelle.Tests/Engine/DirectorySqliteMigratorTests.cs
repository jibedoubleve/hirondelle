using System.Data;
using Hirondelle.Engine;

namespace Hirondelle.Tests.Engine;

/// <summary>
///     Runs the migration tests on the scripts copied in the <c>Migrations</c> directory of the test output.
/// </summary>
public sealed class DirectorySqliteMigratorTests : SqliteMigratorTests
{
    #region Methods

    private protected override IEnumerable<string> Migrate(SqliteMigrator migrator, IDbConnection connection, string fixture)
        => migrator.Migrate(connection, new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "Migrations", fixture)));

    #endregion
}
