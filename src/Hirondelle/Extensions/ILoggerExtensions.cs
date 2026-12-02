using Microsoft.Extensions.Logging;

namespace Hirondelle.Extensions;

internal static class ILoggerExtensions
{
    #region Methods

    public static void LogReferentialIntegrityIfAny(
        this ILogger logger, IReadOnlyCollection<ForeignKeyViolation> violations)
    {
        if (violations.Count == 0) { return; }

        logger.LogWarning(
            "The database contains {ViolationCount} foreign key violation(s) before the migration, they do not block it:{NewLine}{Violations}",
            violations.Count,
            Environment.NewLine,
            string.Join(Environment.NewLine, violations.Select(v => $"- {v}"))
        );
    }

    #endregion
}