using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Talabat.Delivery.API.Filters;

namespace Talabat.Delivery.API.Tests.Infrastructure;

/// <summary>
/// Collects the warnings of <see cref="AgentLastSeenFilter"/>. A sighting that can't be saved never fails the request,
/// so a poll killed in a deadlock would otherwise pass unnoticed.
/// </summary>
public sealed class LostSightings : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _warnings = new();

    public IReadOnlyCollection<string> Warnings => _warnings;

    public ILogger CreateLogger(string categoryName) => new Logger(
        categoryName == typeof(AgentLastSeenFilter).FullName ? _warnings : null);

    public void Dispose()
    {
    }

    private sealed class Logger(ConcurrentQueue<string>? warnings) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => warnings is not null && logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                warnings!.Enqueue($"{formatter(state, exception)} {exception?.Message}");
            }
        }
    }
}
