namespace Hirondelle.Journal;

internal record ValidationError(string Script, ValidationErrorKind Kind, string Message);