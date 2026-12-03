using System.Text.RegularExpressions;
using Hirondelle.Extensions;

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

        if (matches.Count == 0) { throw new MigrationException($"Invalid script name: {fileName}"); }

        var name = matches[0].Groups["name"].Value;

        try
        {
            var version = ParseNormalized(matches[0].Groups["version"].Value);

            return new ScriptInfo(version, name, fileName);
        }
        catch (Exception ex) { throw new MigrationException($"Invalid version in script name: {fileName}", ex); }


        static Version ParseNormalized(string versionString)
            => Version.Parse(versionString).Normalize();
    }

    #endregion
}