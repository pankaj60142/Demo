using log4net;
using log4net.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;

namespace Demo
{
    // Sends what the app logs through ILogger (each request, refused API keys, rate limits, calls to
    // deprecated endpoints, warnings at startup) to log4net too, so it reaches the log file and the Log
    // table. Otherwise it only goes to the console, which nobody sees when the API runs in IIS.
    // What gets through is set by Logging:LogLevel in appsettings.json, as for the console.
    [ProviderAlias("Log4Net")]
    public sealed class Log4NetLoggerProvider : ILoggerProvider
    {
        // The health checks log an error on every /health request while the database is down. Writing those
        // to the Log table would make /health wait for the same database, and it has no rate limit.
        private const string HealthCheckCategory = "Microsoft.Extensions.Diagnostics.HealthChecks";

        public static void AddTo(ILoggingBuilder logging, IHostEnvironment environment)
        {
            // log4net isn't set up in the "Testing" environment (see Log4NetSetup).
            if (environment.IsEnvironment(Log4NetSetup.TestingEnvironment))
            {
                return;
            }
            logging.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, Log4NetLoggerProvider>());
            logging.AddFilter<Log4NetLoggerProvider>(HealthCheckCategory, LogLevel.None);
        }

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) =>
            new Log4NetLogger(LogManager.GetLogger(typeof(Log4NetLoggerProvider).Assembly, categoryName).Logger);

        // log4net is shared by the whole process, and Log4NetFlushService writes what's waiting at shutdown.
        public void Dispose()
        {
        }

        private sealed class Log4NetLogger(log4net.Core.ILogger logger) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logger.IsEnabledFor(ToLog4Net(logLevel));

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    logger.Log(typeof(Log4NetLogger), ToLog4Net(logLevel), formatter(state, exception), exception);
                }
            }

            private static Level ToLog4Net(LogLevel level) => level switch
            {
                LogLevel.Critical => Level.Fatal,
                LogLevel.Error => Level.Error,
                LogLevel.Warning => Level.Warn,
                LogLevel.Information => Level.Info,
                LogLevel.Debug => Level.Debug,
                _ => Level.Trace,
            };
        }
    }
}
