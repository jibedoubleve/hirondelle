using System.Data.Common;
using System.Data.SQLite;
using Microsoft.Data.Sqlite;

namespace Hirondelle.Tests.Utils;

public enum Provider { MicrosoftDataSqlite, SystemDataSQLite }

public static class ProviderExtensions
{
    #region Fields

    public const string InMemory = ":memory:";

    #endregion

    #region Methods

    public static DbConnection CreateConnection(this Provider provider, string path, int timeoutSeconds = 30)
    {
        var cs = $"Data Source={path};Pooling=False;Default Timeout={timeoutSeconds}";
        DbConnection cnn = provider switch
        {
            Provider.MicrosoftDataSqlite => new SqliteConnection(cs),
            Provider.SystemDataSQLite    => new SQLiteConnection(cs),
            _                            => throw new ArgumentOutOfRangeException(nameof(provider))
        };
        cnn.Open();
        return cnn;
    }

    // The exception the provider throws when SQLite reports an error
    public static Type ExceptionType(this Provider provider) => provider switch
    {
        Provider.MicrosoftDataSqlite => typeof(SqliteException),
        Provider.SystemDataSQLite    => typeof(SQLiteException),
        _                            => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    #endregion
}