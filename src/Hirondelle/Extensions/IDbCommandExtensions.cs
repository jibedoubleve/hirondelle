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

    #endregion
}