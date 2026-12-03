namespace Hirondelle;

public class MigrationIntegrityException(string script, IReadOnlyList<ForeignKeyViolation> violations)
    : MigrationException(BuildMessage(script, violations))
{
    #region Properties

    public string Script { get; } = script;

    public IReadOnlyList<ForeignKeyViolation> Violations { get; } = violations;

    #endregion

    #region Methods

    private static string BuildMessage(string script, IReadOnlyList<ForeignKeyViolation> violations) =>
        $"""
         Script '{script}' breaks the referential integrity, it was rolled back:
         {string.Join(Environment.NewLine, violations.Select(v => $"- {v}"))}
         """;

    #endregion
}