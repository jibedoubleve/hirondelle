using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Hirondelle.Tests.Utils;

/// <summary>
///     Records every log entry, whatever its category: easier to assert than the
///     <c>LogXxx</c> extension methods on a substitute.
/// </summary>
public sealed class FakeLogger : ILogger
{
    #region Properties

    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    #endregion

    #region Methods

    public ILoggerFactory AsFactory()
    {
        var factory = Substitute.For<ILoggerFactory>();
        factory.CreateLogger(Arg.Any<string>()).Returns(this);
        return factory;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception)));

    public IReadOnlyList<string> Warnings() =>
        [.. Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)];

    #endregion
}
