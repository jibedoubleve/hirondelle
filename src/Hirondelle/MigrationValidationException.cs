using Hirondelle.Journal;

namespace Hirondelle;

public class MigrationValidationException(IReadOnlyList<ValidationError> errors)
    : Exception("The validation for the migration failed. See Errors for further information")
{
    #region Properties

    public IReadOnlyList<ValidationError> Errors { get; } = errors;

    #endregion
}