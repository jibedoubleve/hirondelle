using System.Data;
using System.Reflection;

namespace Hirondelle;

/// <summary>
/// Applies the SQL scripts embedded in an assembly to a SQLite database.
/// </summary>
public interface IMigrator
{
    #region Methods

    /// <summary>
    /// Marks the scripts up to <paramref name="target"/> as applied, without running them.
    /// Use it to adopt an existing database.
    /// </summary>
    /// <param name="connection">Connection to the database.</param>
    /// <param name="assembly">Assembly holding the embedded scripts.</param>
    /// <param name="target">Last version to mark as applied (inclusive).</param>
    /// <param name="prefix">Prefix of the embedded script names.</param>
    /// <returns>The scripts marked as applied.</returns>
    IEnumerable<string> Baseline(
        IDbConnection connection, Assembly assembly, Version target, string prefix = "Hirondelle");

    /// <summary>
    /// Runs the scripts not yet applied, in version order.
    /// </summary>
    /// <param name="connection">Connection to the database.</param>
    /// <param name="assembly">Assembly holding the embedded scripts.</param>
    /// <param name="prefix">Prefix of the embedded script names.</param>
    /// <returns>The scripts applied by this call.</returns>
    IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle");

    #endregion
}