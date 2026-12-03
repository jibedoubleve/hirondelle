namespace Hirondelle;

/// <summary>
/// A row that breaks a foreign key constraint, as reported by <c>PRAGMA foreign_key_check</c>.
/// </summary>
/// <param name="Table">The table holding the row with the foreign key (the child table).</param>
/// <param name="Parent">The table the foreign key points to (the parent table).</param>
/// <param name="Columns">The foreign key columns, comma-separated.</param>
/// <param name="Values">The values of these columns in the row, comma-separated.</param>
public sealed record ForeignKeyViolation(string Table, string Parent, string Columns, string Values)
{
    #region Methods

    public override string ToString() => $"{Table}({Columns}) = ({Values}) has no match in '{Parent}'";

    #endregion
}
