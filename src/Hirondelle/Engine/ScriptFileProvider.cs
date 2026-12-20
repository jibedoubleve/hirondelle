using Hirondelle.Scripts;

namespace Hirondelle.Engine;

internal static class FileScriptProvider
{
    #region Methods

    private static IEnumerable<Script> FetchScripts(DirectoryInfo directory)
    {
        var files = directory.GetFiles("*", SearchOption.AllDirectories)
                             .Where(f => f.FullName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                             .ToArray();

        if (!files.Any())
        {
            throw new MigrationException($"Directory '{directory.FullName}' does not contain any .sql files.");
        }

        foreach (var file in files)
        {
            using var stream = file.OpenRead();
            using var reader = new StreamReader(stream);
            yield return new Script(
                file.Name,
                reader.ReadToEnd()
            );
        }
    }

    public static ScriptCollection Fetch(DirectoryInfo directory)
        => directory.Exists
            ? new ScriptCollection(FetchScripts(directory))
            : throw new MigrationException($"Directory '{directory.FullName}' does not exist.");

    #endregion
}