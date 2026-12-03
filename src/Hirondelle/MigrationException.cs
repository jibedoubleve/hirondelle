namespace Hirondelle;

public class MigrationException : Exception
{
    #region Constructors

    public MigrationException(string message) : base(message) { }

    public MigrationException(string? message, Exception innerException) : base(message, innerException) { }

    #endregion
}