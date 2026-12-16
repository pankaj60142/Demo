using Microsoft.Extensions.Diagnostics.HealthChecks;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // /health isn't rate limited, so the database check's result is kept for a few seconds
    // and shared by requests that arrive while it runs.
    public class DatabaseHealthCacheTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private sealed class ManualTime : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now;
        }

        private readonly ManualTime _time = new();
        private int _checks;

        private Task<HealthCheckResult> Check(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _checks);
            return Task.FromResult(HealthCheckResult.Healthy());
        }

        [Fact]
        public async Task WithinTheWindow_TheResultIsReused()
        {
            var cache = new DatabaseHealthCache(_time);

            for (var i = 0; i < 100; i++)
            {
                Assert.Equal(HealthStatus.Healthy, (await cache.GetAsync(Check, TimeSpan.FromSeconds(5), Ct)).Status);
            }

            Assert.Equal(1, _checks);
        }

        [Fact]
        public async Task AfterTheWindow_TheDatabaseIsCheckedAgain()
        {
            var cache = new DatabaseHealthCache(_time);
            await cache.GetAsync(Check, TimeSpan.FromSeconds(5), Ct);

            _time.Now += TimeSpan.FromSeconds(4);
            await cache.GetAsync(Check, TimeSpan.FromSeconds(5), Ct);
            Assert.Equal(1, _checks);

            _time.Now += TimeSpan.FromSeconds(2);
            await cache.GetAsync(Check, TimeSpan.FromSeconds(5), Ct);
            Assert.Equal(2, _checks);
        }

        [Fact]
        public async Task AZeroWindow_ChecksEveryTime()
        {
            var cache = new DatabaseHealthCache(_time);

            await cache.GetAsync(Check, TimeSpan.Zero, Ct);
            await cache.GetAsync(Check, TimeSpan.Zero, Ct);

            Assert.Equal(2, _checks);
        }

        [Fact]
        public async Task RequestsDuringACheck_ShareIt()
        {
            var cache = new DatabaseHealthCache(_time);
            var release = new TaskCompletionSource<HealthCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<HealthCheckResult> Slow(CancellationToken _)
            {
                Interlocked.Increment(ref _checks);
                return release.Task;
            }

            var waiting = new Task<HealthCheckResult>[20];
            for (var i = 0; i < waiting.Length; i++)
            {
                waiting[i] = cache.GetAsync(Slow, TimeSpan.Zero, Ct);
            }
            release.SetResult(HealthCheckResult.Unhealthy("down"));
            var results = await Task.WhenAll(waiting);

            Assert.Equal(1, _checks);
            Assert.All(results, r => Assert.Equal(HealthStatus.Unhealthy, r.Status));
        }

        [Fact]
        public async Task ACallerGivingUp_DoesNotCancelTheSharedCheck()
        {
            var cache = new DatabaseHealthCache(_time);
            var release = new TaskCompletionSource<HealthCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken seen = default;
            Task<HealthCheckResult> Slow(CancellationToken token)
            {
                seen = token;
                return release.Task;
            }

            using var impatient = new CancellationTokenSource();
            var first = cache.GetAsync(Slow, TimeSpan.FromSeconds(5), impatient.Token);
            var second = cache.GetAsync(Slow, TimeSpan.FromSeconds(5), Ct);
            impatient.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.False(seen.IsCancellationRequested);
            release.SetResult(HealthCheckResult.Healthy());
            Assert.Equal(HealthStatus.Healthy, (await second).Status);
        }
    }
}
