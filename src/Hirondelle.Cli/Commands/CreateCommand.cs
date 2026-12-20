using System.ComponentModel;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Hirondelle.Cli.Commands;

[Description("Create a new SQLite database by running the DDL scripts of a directory.")]
public class CreateCommand(IMigrator migrator, ILoggerFactory loggerFactory) : Command<CreateCommandSettings>
{
    #region Fields

    private readonly ILoggerFactory _loggerFactory = loggerFactory;
    private readonly IMigrator _migrator = migrator;

    #endregion

    #region Methods

    private SqliteConnection BuildConnection(string dbPath)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Pooling = false // otherwise the file stays locked after Dispose() and cannot be deleted on failure
        }.ToString();
        return new SqliteConnection(cs);
    }


    public override int Execute(
        CommandContext context, CreateCommandSettings settings, CancellationToken cancellationToken)
    {
        var handler = new FileHandler(settings.Output, _loggerFactory.CreateLogger<FileHandler>());
        var isCreating = false; // true once the output file is ours: on failure, it is deleted and the backup restored
        try
        {
            if (!Directory.Exists(settings.Script))
            {
                throw new DirectoryNotFoundException($"Directory '{settings.Script}' not found");
            }

            if (File.Exists(settings.Output))
            {
                if (!settings.Overwrite)
                {
                    throw new NotSupportedException(
                        $"Output file '{settings.Output}' already exists. Use --overwrite to replace it");
                }

                handler.Backup();
                if (!handler.Delete())
                {
                    throw new IOException($"Cannot delete the output file '{settings.Output}'");
                }
            }

            isCreating = true;
            var dir = new DirectoryInfo(settings.Script);
            using var cnn = BuildConnection(settings.Output);
            _ = _migrator.Migrate(cnn, dir);

            handler.DeleteBackup();
            return 0;
        }
        catch (Exception ex)
        {
            if (settings.Verbose) { AnsiConsole.WriteException(ex); }
            else { AnsiConsole.MarkupLine($"[Red]{ex.Message.EscapeMarkup()}[/]"); }

            // The backup is kept when the original file cannot be put back, so that nothing is lost
            if (!isCreating || (handler.Delete() && handler.Restore())) { handler.DeleteBackup(); }

            return 1;
        }
    }

    #endregion
}