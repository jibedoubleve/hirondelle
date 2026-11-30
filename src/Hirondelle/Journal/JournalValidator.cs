using Hirondelle.Scripts;
using Microsoft.Extensions.Logging;

namespace Hirondelle.Journal;

internal class JournalValidator
{
    #region Fields

    private readonly IEnumerable<JournalEntry> _journal;
    private readonly ILogger<JournalValidator> _logger;

    #endregion

    #region Constructors

    public JournalValidator(IEnumerable<JournalEntry> journal, ILoggerFactory factory)
    {
        _journal = journal;
        _logger = factory.CreateLogger<JournalValidator>();
    }

    #endregion

    #region Methods

    private void ValidateMismatchAndMissing(List<ValidationError> errors, IReadOnlyCollection<Script> scripts)
    {
        var scriptDic = scripts.ToDictionary(s => s.Info.FileName);
        foreach (var journalEntry in _journal)
        {
            if (!scriptDic.TryGetValue(journalEntry.Script, out var script))
            {
                errors.Add(new ValidationError(
                    journalEntry.Script,
                    ValidationErrorKind.MissingResource,
                    $"Script '{journalEntry.Script}' is missing after it was applied..."
                ));
                _logger.LogWarning("Script '{Script}' is missing after it was applied", journalEntry.Script);
                continue;
            }

            if (journalEntry.Hash != script.Hash)
            {
                errors.Add(new ValidationError(
                    journalEntry.Script,
                    ValidationErrorKind.HashMismatch,
                    $"Script '{journalEntry.Script}' has been modified after it was applied..."
                ));
                _logger.LogWarning("Script '{Script}' has been modified after it was applied", journalEntry.Script);
            }
        }
    }

    private void ValidateVersion(List<ValidationError> errors, IReadOnlyCollection<Script> scripts)
    {
        var maxVersion = _journal.Max(e => ScriptInfo.Parse(e.Script).Version);
        var applied = _journal.Select(e => e.Script).ToHashSet();
        var err = scripts.Where(s => !applied.Contains(s.Info.FileName))
                         .Where(script => script.Info.Version < maxVersion)
                         .Select(script => {
                                 _logger.LogWarning(
                                     "Script '{FileName}' has a lower version than the latest applied script",
                                     script.Info.FileName);
                                 return new ValidationError(
                                     script.Info.FileName,
                                     ValidationErrorKind.VersionBelowLatest,
                                     $"Script '{script.Info.FileName}' has a lower version than the latest applied script..."
                                 );
                             }
                         ).ToList();

        errors.AddRange(err);
    }

    public IReadOnlyList<ValidationError> Validate(IReadOnlyCollection<Script> scripts)
    {
        var errors = new List<ValidationError>();

        ValidateMismatchAndMissing(errors, scripts);
        ValidateVersion(errors, scripts);

        return errors;
    }

    #endregion
}