using System.Data;
using System.Reflection;

namespace Hirondelle;

/// <summary>
///     Applies the SQL scripts embedded in an assembly to a SQLite database.
/// </summary>
public interface IMigrator
{
    #region Methods

    /// <summary>
    ///     Marks the scripts up to <paramref name="target" /> as applied, without running them.
    ///     Use it to adopt an existing database.
    /// </summary>
    /// <param name="connection">Connection to the database.</param>
    /// <param name="assembly">Assembly holding the embedded scripts.</param>
    /// <param name="target">Last version to mark as applied (inclusive).</param>
    /// <param name="prefix">Prefix of the embedded script names.</param>
    /// <returns>The scripts marked as applied.</returns>
    IEnumerable<string> Baseline(
        IDbConnection connection, Assembly assembly, Version target, string prefix = "Hirondelle");

    /// <summary>
    ///     Runs the scripts not yet applied, in version order.
    /// </summary>
    /// <param name="connection">Connection to the database.</param>
    /// <param name="assembly">Assembly holding the embedded scripts.</param>
    /// <param name="prefix">Prefix of the embedded script names.</param>
    /// <returns>The scripts applied by this call.</returns>
    IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle");

    /// <summary>
    ///     Runs the scripts of <paramref name="directory" /> not yet applied, in version order.
    ///     Only the <c>.sql</c> files are read; the other files are ignored.
    /// </summary>
    /// <remarks>
    ///     A script name is a version of 3 or 4 numbers, an optional name after <c>_</c> or <c>-</c>,
    ///     and the <c>.sql</c> extension: <c>&lt;version&gt;[_&lt;name&gt;].sql</c>
    ///     (e.g. <c>1.0.0_create_tables.sql</c>, <c>1.1.0.1-seed-users.sql</c>, <c>2.0.0.sql</c>).
    /// </remarks>
    /// <param name="connection">Connection to the database.</param>
    /// <param name="directory">Directory holding the scripts.</param>
    /// <returns>The scripts applied by this call.</returns>
    /// <exception cref="MigrationException">A <c>.sql</c> file does not follow the naming convention.</exception>
    IEnumerable<string> Migrate(IDbConnection connection, DirectoryInfo directory);

    #endregion
}