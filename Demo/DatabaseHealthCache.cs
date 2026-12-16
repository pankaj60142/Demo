using Microsoft.Extensions.Diagnostics.HealthChecks;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Demo
{
    // Keeps the database check's result for a few seconds (HealthCheck:CacheSeconds, default 5; 0 turns it off),
    // and lets requests that arrive while a check is running share it. /health isn't rate limited, so load
    // balancers and monitors never get 429; this keeps a flood of /health requests from reaching the database.
    public class DatabaseHealthCache
    {
        public const string CacheSecondsSetting = "HealthCheck:CacheSeconds";
        public const int DefaultCacheSeconds = 5;

        // How long one shared check may take; the same as the timeout /health gives the check.
        public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(10);

        private readonly TimeProvider _time;
        private readonly object _lock = new();
        private Task<HealthCheckResult> _current;
        private DateTimeOffset _expires;

        public DatabaseHealthCache(TimeProvider time)
        {
            _time = time;
        }

        // check gets a token that ends after CheckTimeout, not the caller's, since other requests may share it.
        public Task<HealthCheckResult> GetAsync(Func<CancellationToken, Task<HealthCheckResult>> check, TimeSpan keepFor, CancellationToken cancellationToken)
        {
            Task<HealthCheckResult> task;
            lock (_lock)
            {
                var stillValid = _current is not null
                    && (!_current.IsCompleted || _time.GetUtcNow() < _expires);
                if (!stillValid)
                {
                    _current = RunAsync(check, keepFor);
                }
                task = _current;
            }
            return task.WaitAsync(cancellationToken);
        }

        private async Task<HealthCheckResult> RunAsync(Func<CancellationToken, Task<HealthCheckResult>> check, TimeSpan keepFor)
        {
            await Task.Yield(); // so the lock is released before the check starts
            using var timeout = new CancellationTokenSource(CheckTimeout, _time);
            try
            {
                return await check(timeout.Token);
            }
            catch (OperationCanceledException ex)
            {
                return HealthCheckResult.Unhealthy("The database check timed out.", ex);
            }
            finally
            {
                lock (_lock)
                {
                    _expires = _time.GetUtcNow() + keepFor;
                }
            }
        }
    }
}
