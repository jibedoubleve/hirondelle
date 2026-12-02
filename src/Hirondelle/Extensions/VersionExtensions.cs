namespace Hirondelle.Extensions;

internal static class VersionExtensions
{
    #region Methods

    public static Version Normalize(this Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return new Version(
            version.Major,
            version.Minor,
            version.Build == -1 ? 0 : version.Build,
            version.Revision == -1 ? 0 : version.Revision
        );
    }

    #endregion
}