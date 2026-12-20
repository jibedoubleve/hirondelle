using Hirondelle;
using Hirondelle.Cli.Commands;
using Hirondelle.Cli.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Spectre.Console.Cli;

var services = new ServiceCollection();

services.AddLogging(cfg => cfg.AddConsole(o => o.FormatterName = LevelMessageFormatter.FormaterName)
                              .AddConsoleFormatter<LevelMessageFormatter, ConsoleFormatterOptions>())
        .AddHirondelle();

var app = new CommandApp(new TypeRegistrar(services));
app.Configure(config =>
{
    config.SetApplicationName("hir"); // otherwise the help shows "Hirondelle.Cli.dll"
    config.AddCommand<CreateCommand>("create");
});

return await app.RunAsync(args);