namespace Hirondelle;

public class MigrationConcurrencyException : MigrationException
{
    #region Constructors

    public MigrationConcurrencyException(string script, Exception innerException)
        : base(BuildMessage(script), innerException) =>
        Script = script;

    public MigrationConcurrencyException(Exception innerException)
        : base(BuildMessage(null), innerException) { }

    #endregion

    #region Properties

    public string? Script { get; }

    #endregion

    #region Methods

    private static string BuildMessage(string? script) => script is null
        ? """
          The table '__migration_history' was created by another migration running at the same time. 

          The database is consistent: run the migration again.
          """
        : $"""
           Script '{script}' was applied by another migration running at the same time. 

           The database is consistent: run the migration again.
           """;

    #endregion
}