namespace Hirondelle;

public sealed record ForeignKeyViolation(string Table, string Parent, string Columns, string Values)
{
    #region Methods

    public override string ToString() => $"{Table}({Columns}) = ({Values}) has no match in '{Parent}'";

    #endregion
}
