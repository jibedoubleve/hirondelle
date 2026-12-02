using System.Data;

namespace Hirondelle.Extensions;

internal static class IDbCommandExtensions
{
    #region Methods

    public static void CreateParameter(this IDbCommand cmd, string name, string value)
    {
        var parameter = cmd.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        cmd.Parameters.Add(parameter);
    }

    public static bool GetForeignKey(this IDbConnection cnn)
    {
        using var cmd = cnn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys;";
        return Convert.ToInt64(cmd.ExecuteScalar()) == 1;
    }

    public static void SetForeignKey(this IDbConnection cnn, bool isActivated = true)
    {
        var sql = isActivated
            ? "PRAGMA foreign_keys = ON;"
            : "PRAGMA foreign_keys = OFF;";

        using var cmd = cnn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    #endregion
}