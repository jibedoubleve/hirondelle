using Hirondelle.Scripts;

namespace Hirondelle.Journal;

internal class JournalValidator
{
    #region Fields

    private readonly IEnumerable<JournalEntry> _journal;

    #endregion

    #region Constructors

    public JournalValidator(IEnumerable<JournalEntry> journal) => _journal = journal;

    #endregion

    #region Methods

    public IReadOnlyList<ValidationError> Validate(IReadOnlyCollection<Script> scripts)
    {
        var fileNames = _journal.ToDictionary(s => s.Script);
        var errors = new List<ValidationError>();

        foreach (var script in scripts)
        {
            if (!fileNames.TryGetValue(script.Info.FileName, out var fileName))
            {
                // missing resource
                continue;
            }

            if (script.Hash != fileName!.Hash)
            {
                // hash mismatch
                errors.Add(new ValidationError(
                    script.Info.FileName,
                    ValidationErrorKind.HashMismatch,
                    $"Script '{script.Info.FileName}' has been modified after it was applied..."
                ));
            }
        }

        return errors;
    }

    #endregion
}