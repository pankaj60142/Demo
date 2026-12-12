using log4net;
using log4net.Repository;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Demo
{
    // log4net batches Log table entries in memory (see Log4Net.config). This service writes
    // waiting entries every few seconds, so they don't sit in the buffer when the app is quiet,
    // and once more when the app shuts down, so nothing is lost on a normal stop.
    public sealed class Log4NetFlushService : BackgroundService
    {
        private const int FlushTimeoutMilliseconds = 10_000;
        private readonly TimeSpan _interval;

        public Log4NetFlushService(IConfiguration configuration)
        {
            // Log4Net:FlushIntervalSeconds, default 5.
            var seconds = configuration.GetValue("Log4Net:FlushIntervalSeconds", 5.0);
            _interval = TimeSpan.FromSeconds(Math.Max(seconds, 0.1));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(_interval);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    Flush();
                }
            }
            catch (OperationCanceledException)
            {
                // The app is stopping; StopAsync does the final flush.
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            await base.StopAsync(cancellationToken);
            Flush();
        }

        private static void Flush()
        {
            ILoggerRepository repository = LogManager.GetRepository(typeof(Log4NetFlushService).Assembly);
            if (repository is LoggerRepositorySkeleton skeleton)
            {
                skeleton.Flush(FlushTimeoutMilliseconds);
            }
        }
    }
}
