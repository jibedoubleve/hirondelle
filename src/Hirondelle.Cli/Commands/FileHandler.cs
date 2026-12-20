using Microsoft.Extensions.Logging;

namespace Hirondelle.Cli.Commands;

public class FileHandler(string source, ILogger<FileHandler> logger)
{
    #region Fields

    private readonly string _backup = Path.Combine(Path.GetTempPath(), $"{Path.GetRandomFileName()}.sqlite");
    private bool _hasBackup;

    private readonly ILogger<FileHandler> _logger = logger;
    private readonly string _source = source;

    #endregion

    #region Methods

    public void Backup()
    {
        if (!File.Exists(_source))
        {
            _logger.LogInformation("The file '{Path}' does not exist, nothing to back up", _source);
            return;
        }

        _logger.LogInformation("Backing up file '{Path}' into '{Backup}'", _source, _backup);
        File.Copy(_source, _backup, true);
        _hasBackup = true;
    }

    /// <summary>
    ///     Deletes the file.
    /// </summary>
    /// <returns><c>true</c> if the file no longer exists; otherwise <c>false</c></returns>
    public bool Delete()
    {
        try
        {
            _logger.LogInformation("Deleting file '{Path}'", _source);
            if (File.Exists(_source)) { File.Delete(_source); }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting file '{Path}'", _source);
            return false;
        }
    }

    public void DeleteBackup()
    {
        if (!_hasBackup) { return; }

        try
        {
            _logger.LogInformation("Deleting backup '{Backup}'", _backup);
            File.Delete(_backup);
            _hasBackup = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting backup '{Backup}'", _backup);
        }
    }

    /// <summary>
    ///     Puts the backup back in place of the file, if a backup was made.
    /// </summary>
    /// <returns><c>false</c> if the backup exists but could not be restored; otherwise <c>true</c></returns>
    public bool Restore()
    {
        if (!_hasBackup)
        {
            _logger.LogInformation("No backup, no restore");
            return true;
        }

        try
        {
            _logger.LogInformation("Restoring file '{Path}' from '{Backup}'", _source, _backup);
            File.Copy(_backup, _source, true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restoring file '{Path}', the backup is kept in '{Backup}'", _source, _backup);
            return false;
        }
    }

    #endregion
}
