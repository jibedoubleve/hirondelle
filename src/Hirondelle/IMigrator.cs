using System.Data;
using System.Reflection;

namespace Hirondelle;

public interface IMigrator
{
    #region Methods

    IEnumerable<string> Baseline(
        IDbConnection connection, Assembly assembly, Version target, string prefix = "Hirondelle");

    IEnumerable<string> Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle");

    #endregion
}