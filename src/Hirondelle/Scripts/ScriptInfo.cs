using System.Text.RegularExpressions;

namespace Hirondelle.Scripts;

internal sealed partial record ScriptInfo
{
    #region Constructors

    private ScriptInfo(Version version, string name, string fileName)
    {
        Version = version;
        Name = name;
        FileName = fileName;
    }

    #endregion

    #region Properties

    public string FileName { get; }
    public string Name { get; }
    public Version Version { get; }

    #endregion

    #region Methods

    [GeneratedRegex(@"^(?<version>\d+\.\d+\.\d+(?:\.\d+)?)(?:[_-](?<name>[^.\s]+))?\.sql\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameParser();

    public static ScriptInfo Parse(string scriptName)
    {
        ArgumentNullException.ThrowIfNull(scriptName);

        var fileName = scriptName[(scriptName.LastIndexOfAny(['\\', '/']) + 1)..];
        var matches = NameParser().Matches(fileName);

        if (matches.Count == 0) { throw new ArgumentException($"Invalid script name: {fileName}"); }

        var name = matches[0].Groups["name"].Value;

        try
        {
            var version = ParseNormalized(matches[0].Groups["version"].Value);

            return new ScriptInfo(version, name, fileName);
        }
        catch (Exception ex) { throw new ArgumentException($"Invalid version in script name: {fileName}", ex); }


        static Version ParseNormalized(string versionString)
        {
            var parsed = Version.Parse(versionString);
            return new Version(
                parsed.Major,
                parsed.Minor,
                Math.Max(parsed.Build, 0),
                Math.Max(parsed.Revision, 0));
        }
    }

    #endregion
}