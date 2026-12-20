using System.ComponentModel;
using Spectre.Console.Cli;

namespace Hirondelle.Cli.Commands;

/// <inheritdoc />
public class CreateCommandSettings : CommandSettings
{
    #region Properties

    [CommandOption("-o|--output")]
    [Description("Path of the database file to create.")]
    public required string Output { get; init; }

    [CommandOption("--overwrite")]
    [Description("Delete the output file if it already exists, then create the database.")]
    [DefaultValue(false)]
    public required bool Overwrite { get; init; }

    [CommandOption("-s|--scripts")]
    [Description("Directory that contains the DDL scripts to run against the new database.")]
    public required string Script { get; init; }

    [CommandOption("-v|--verbose")]
    [Description("Show stacktrace on error")]
    [DefaultValue(false)]
    public required bool Verbose { get; init; }

    #endregion
}