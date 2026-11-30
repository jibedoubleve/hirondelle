namespace Hirondelle.Journal;

public record ValidationError(string Script, ValidationErrorKind Kind, string Message);