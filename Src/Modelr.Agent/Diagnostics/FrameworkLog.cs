using Microsoft.Extensions.Logging;
using Modelr.Core.Diagnostics;

namespace Modelr.Agent.Diagnostics;

/// <summary>Passes ASP.NET Core's own warnings and errors to our log, so they are redacted too.</summary>
internal sealed class FrameworkLog(DiagLog log) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Category(log, categoryName);

    public void Dispose()
    {
    }

    private sealed class Category(DiagLog log, string name) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            string message = formatter(state, exception) + (exception is null ? "" : " " + exception);
            log.Framework(logLevel == LogLevel.Warning ? DiagLevel.Warn : DiagLevel.Error, name, message);
        }
    }
}
