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
        var scriptDic = scripts.ToDictionary(s => s.Info.FileName);
        var errors = new List<ValidationError>();

        foreach (var journalEntry in _journal)
        {
            if (!scriptDic.TryGetValue(journalEntry.Script, out var script))
            {
                errors.Add(new ValidationError(
                    journalEntry.Script,
                    ValidationErrorKind.MissingResource,
                    $"Script '{journalEntry.Script}' is missing after it was applied..."
                ));
                continue;
            }

            if (journalEntry.Hash != script.Hash)
            {
                // hash mismatch
                errors.Add(new ValidationError(
                    journalEntry.Script,
                    ValidationErrorKind.HashMismatch,
                    $"Script '{journalEntry.Script}' has been modified after it was applied..."
                ));
            }
        }

        return errors;
    }

    #endregion
}