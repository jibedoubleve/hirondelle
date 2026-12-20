using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace Hirondelle.Cli.Infrastructure;

internal sealed class LevelMessageFormatter() : ConsoleFormatter(FormaterName)
{
    #region Fields

    public const string FormaterName = "level-message";

    #endregion

    #region Methods

    public override void Write<TState>(
        in LogEntry<TState> logEntry,
        IExternalScopeProvider? scopeProvider,
        TextWriter textWriter)
    {
        var message = logEntry.Formatter(logEntry.State, logEntry.Exception);
        if (message is null && logEntry.Exception is null) { return; }

        var (label, color) = logEntry.LogLevel switch
        {
            LogLevel.Trace       => ("trce", "\e[90m"), // gris
            LogLevel.Debug       => ("dbug", "\e[90m"),
            LogLevel.Information => ("info", "\e[32m"), // vert
            LogLevel.Warning     => ("warn", "\e[33m"), // jaune
            LogLevel.Error       => ("fail", "\e[31m"), // rouge
            LogLevel.Critical    => ("crit", "\e[97;41m"), // blanc sur rouge
            _                    => ("    ", "")
        };

        textWriter.Write($"{color}{label}\e[0m: {message}");
        if (logEntry.Exception is not null)
        {
            textWriter.Write($"{Environment.NewLine}{logEntry.Exception}");
        }

        textWriter.WriteLine();
    }

    #endregion
}