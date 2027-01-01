using Demo.Services.Repository;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // Security headers, the request size limit, the error handler, and what is logged about each request.
    public class HardeningTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        // Keeps what the app logs under "Demo", so the tests can read it.
        private sealed class LogRecorder : ILoggerProvider
        {
            public ConcurrentQueue<(string Category, LogLevel Level, string Message)> Entries { get; } = new();

            public ILogger CreateLogger(string categoryName) => new Recorder(this, categoryName);

            public void Dispose()
            {
            }

            public string[] Messages(Type source) =>
                Entries.Where(e => e.Category == source.FullName).Select(e => e.Message).ToArray();

            private sealed class Recorder(LogRecorder owner, string category) : ILogger
            {
                public IDisposable BeginScope<TState>(TState state) => null;
                public bool IsEnabled(LogLevel logLevel) => true;
                public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) =>
                    owner.Entries.Enqueue((category, logLevel, formatter(state, exception)));
            }
        }

        private readonly LogRecorder _logs = new();

        private WebApplicationFactory<Program> CreateFactory(string environment = "Testing", int reads = 0, int writes = 0,
            Func<IServiceProvider, IAccountRepository> repository = null) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.UseTestApiKey();
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Database:Provider"] = "InMemory",
                    ["RateLimiting:ReadsPerMinute"] = reads.ToString(),
                    ["RateLimiting:WritesPerMinute"] = writes.ToString(),
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton(repository ?? (_ => new FakeAccountRepository()));
                    services.AddSingleton<ILoggerProvider>(_logs);
                });
            });

        // The request line is logged after the response is sent, so it can arrive just after the client has the answer.
        private async Task<string[]> WaitForMessages(Type source, int count)
        {
            for (var i = 0; i < 50 && _logs.Messages(source).Length < count; i++)
            {
                await Task.Delay(20, Ct);
            }
            return _logs.Messages(source);
        }

        [Theory]
        [InlineData("/accounts")]
        [InlineData("/accounts/999")]
        [InlineData("/Account/GetAllAccounts")]
        [InlineData("/health")]
        public async Task EveryResponse_HasTheSecurityHeaders(string path)
        {
            using var factory = CreateFactory();

            var response = await factory.CreateClient().GetAsync(path, Ct);

            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        }

        [Fact]
        public async Task OnlyAnswersToAnApiKey_AreNotStored()
        {
            using var factory = CreateFactory();

            var withKey = await factory.CreateClientWithApiKey().GetAsync("/accounts/changes", Ct);
            var without = await factory.CreateClient().GetAsync("/accounts/changes", Ct);

            Assert.True(withKey.Headers.CacheControl?.NoStore);
            Assert.Equal(HttpStatusCode.Unauthorized, without.StatusCode);
            Assert.Null(without.Headers.CacheControl);
        }

        [Theory]
        [InlineData("Production", true)]
        [InlineData("Development", false)]
        public async Task Hsts_IsSentOverHttpsOutsideDevelopment(string environment, bool expected)
        {
            using var factory = CreateFactory(environment);
            var client = factory.CreateClient(new() { BaseAddress = new Uri("https://api.example.com") });

            var response = await client.GetAsync("/accounts", Ct);

            Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
        }

        [Fact]
        public async Task AnUnhandledError_GivesA500WithoutDetails()
        {
            using var factory = CreateFactory("Production", repository: _ => throw new InvalidOperationException("secret detail"));

            var response = await factory.CreateClientWithApiKey().GetAsync("/accounts", Ct);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("secret detail", body);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal(500, problem.RootElement.GetProperty("status").GetInt32());
            var line = Assert.Single(await WaitForMessages(typeof(RequestLogging), 1));
            Assert.Contains("GET /accounts answered 500", line);
        }

        [Fact]
        public async Task ABodyOverTheLimit_Gets413()
        {
            // The limit is enforced by the real server, not by the in-memory test server.
            using var factory = CreateFactory("Production").WithWebHostBuilder(builder => builder.UseUrls("http://127.0.0.1:0"));
            factory.UseKestrel();
            factory.StartServer();
            var client = factory.CreateClientWithApiKey();

            var tooLarge = await client.PostAsJsonAsync("/accounts",
                new { accountName = new string('x', SecurityHeaders.MaxRequestBodyBytes), snam = "BIG" }, Ct);
            var fits = await client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = "TST004" }, Ct);

            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
            Assert.Equal(HttpStatusCode.Created, fits.StatusCode);
            Assert.False(fits.Headers.Contains("Server"));
        }

        [Fact]
        public async Task EachRequest_IsLoggedWithTheClientButNotTheQueryOrTheKey()
        {
            using var factory = CreateFactory();

            await factory.CreateClientWithApiKey().GetAsync("/accounts?search=Happy", Ct);

            var line = Assert.Single(await WaitForMessages(typeof(RequestLogging), 1));
            Assert.Contains("GET /accounts answered 200", line);
            Assert.Contains("key:" + TestApiKey.ClientName, line);
            Assert.DoesNotContain("Happy", line);
            Assert.DoesNotContain(TestApiKey.Value, line);
        }

        [Fact]
        public async Task ACallToADeprecatedEndpoint_IsLoggedWithTheKeysName()
        {
            using var factory = CreateFactory();

            await factory.CreateClientWithApiKey().GetAsync("/Account/GetAccount?searchParameter=Happy", Ct);

            var line = Assert.Single(await WaitForMessages(typeof(Deprecation), 1));
            Assert.Contains("GET /Account/GetAccount called by key:" + TestApiKey.ClientName, line);
            Assert.DoesNotContain("Happy", line);
        }

        [Fact]
        public async Task HealthRequests_AreNotLogged()
        {
            using var factory = CreateFactory();
            var client = factory.CreateClient();

            await client.GetAsync("/health", Ct);
            await client.GetAsync("/accounts", Ct);

            Assert.DoesNotContain("/health", Assert.Single(await WaitForMessages(typeof(RequestLogging), 1)));
        }

        [Fact]
        public async Task RefusedRequests_AreLoggedOnceAMinuteForEachClient()
        {
            using var factory = CreateFactory(reads: 1, writes: 2);
            var client = factory.CreateClient();

            var withKey = factory.CreateClientWithApiKey();
            for (var i = 0; i < 4; i++)
            {
                await withKey.GetAsync("/accounts", Ct);
            }
            client.DefaultRequestHeaders.Add(ApiKeyAuthenticationHandler.HeaderName, "wrong");
            for (var i = 0; i < 4; i++)
            {
                await client.DeleteAsync("/accounts/1", Ct);
            }

            Assert.Equal(2, _logs.Messages(typeof(RateLimiting)).Length); // one for the key, one for the address
            Assert.Single(_logs.Messages(typeof(ApiKeyAuthenticationHandler)), m => m.Contains("unknown API key"));
            // 1 read and 2 writes were answered; the 429s aren't logged as requests.
            Assert.Equal(3, (await WaitForMessages(typeof(RequestLogging), 3)).Length);
        }

        private sealed class Clock : TimeProvider
        {
            public DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now;
        }

        [Fact]
        public void LogThrottle_LetsAClientThroughAgainAfterAMinute()
        {
            var clock = new Clock();
            var throttle = new LogThrottle(clock);

            Assert.True(throttle.ShouldLog("key", "a"));
            Assert.False(throttle.ShouldLog("key", "a"));
            Assert.True(throttle.ShouldLog("rate", "a"));
            Assert.True(throttle.ShouldLog("key", "b"));
            clock.Now += TimeSpan.FromMinutes(1);
            Assert.True(throttle.ShouldLog("key", "a"));
        }

        [Fact]
        public void LogThrottle_HasAMaximumForAllClients()
        {
            var throttle = new LogThrottle(new Clock());

            var logged = Enumerable.Range(0, LogThrottle.MaxPerMinute + 50).Count(i => throttle.ShouldLog("key", i.ToString()));

            Assert.Equal(LogThrottle.MaxPerMinute, logged);
        }
    }
}
