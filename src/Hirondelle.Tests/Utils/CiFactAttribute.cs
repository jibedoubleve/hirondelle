using System.Runtime.CompilerServices;
using Xunit;

namespace Hirondelle.Tests.Utils;

public class CiFactAttribute : FactAttribute
{
    #region Constructors

    public CiFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = "Runs on the CI server only (set CI=true to run it locally)";
        SkipType = typeof(CiFactAttribute);
        SkipUnless = nameof(IsCi);
    }

    #endregion

    #region Properties

    public static bool IsCi =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    #endregion
}