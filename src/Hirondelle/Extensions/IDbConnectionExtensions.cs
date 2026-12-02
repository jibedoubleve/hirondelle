using System.Data;

namespace Hirondelle.Extensions;

internal static class IDbConnectionExtensions
{
    #region Methods

    public static bool EnsureOpen(this IDbConnection connection)
    {
        var isClosed = connection.State != ConnectionState.Open;
        if (isClosed) { connection.Open(); }

        return isClosed;
    }

    #endregion
}