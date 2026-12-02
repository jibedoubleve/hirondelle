using System.Runtime.CompilerServices;
using Xunit;

namespace Hirondelle.Tests.Utils;

public class CiTheoryAttribute : TheoryAttribute
{
    #region Constructors

    public CiTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = "Runs on the CI server only (set CI=true to run it locally)";
        SkipType = typeof(CiFactAttribute);
        SkipUnless = nameof(CiFactAttribute.IsCi);
    }

    #endregion
}
