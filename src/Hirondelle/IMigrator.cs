using System.Data;
using System.Reflection;

namespace Hirondelle;

public interface IMigrator
{
    #region Methods

    void Migrate(IDbConnection connection, Assembly assembly, string prefix = "Hirondelle");

    #endregion
}