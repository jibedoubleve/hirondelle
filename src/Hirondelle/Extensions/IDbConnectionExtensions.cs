using System.Data;
using System.Data.Common;

namespace Hirondelle.Extensions;

internal static class IDbConnectionExtensions
{
    #region Methods

    public static bool EnsureOpen(this IDbConnection cnn)
    {
        var isClosed = cnn.State != ConnectionState.Open;
        if (isClosed) { cnn.Open(); }

        return isClosed;
    }

    public static void EnsureSqlite(this IDbConnection cnn)
    {
        using var cmd = cnn.CreateCommand();
        cmd.CommandText = "select sqlite_version();";
        try
        {
            cmd.ExecuteScalar();
        }
        catch (DbException ex)
        {
            throw new MigrationException(
                "Hirondelle only supports SQLite: the connection does not point to a SQLite database.",
                ex
            );
        }
    }

    #endregion
}