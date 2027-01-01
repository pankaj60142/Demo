using Demo.Services.Repository;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    // Each client gets a number of requests per minute: one count for reads with a valid key,
    // another for changes and for requests without a valid key.
    public class RateLimitingTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private static WebApplicationFactory<Program> CreateFactory(int? reads, int? writes) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                var settings = new Dictionary<string, string>
                {
                    ["Database:Provider"] = "InMemory",
                    ["Authentication:ApiKeys:app-one"] = "key-one",
                    ["Authentication:ApiKeys:app-two"] = "key-two",
                };
                if (reads is not null) settings["RateLimiting:ReadsPerMinute"] = reads.ToString();
                if (writes is not null) settings["RateLimiting:WritesPerMinute"] = writes.ToString();
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(new FakeAccountRepository());
                });
            });

        private static HttpRequestMessage Rename(string key)
        {
            var request = new HttpRequestMessage(HttpMethod.Patch, "/accounts/by-snam/TST001")
            {
                Content = JsonContent.Create(new { accountName = "Happy" }),
            };
            if (key is not null) request.Headers.Add(ApiKeyAuthenticationHandler.HeaderName, key);
            return request;
        }

        private static HttpRequestMessage Read(string key = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/accounts");
            if (key is not null) request.Headers.Add(ApiKeyAuthenticationHandler.HeaderName, key);
            return request;
        }

        [Fact]
        public async Task Reads_OverTheLimit_Get429WithRetryAfter()
        {
            using var factory = CreateFactory(reads: 3, writes: null);
            var client = factory.CreateClient();

            for (var i = 0; i < 3; i++)
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Read("key-one"), Ct)).StatusCode);
            }
            var refused = await client.SendAsync(Read("key-one"), Ct);

            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            var retryAfter = int.Parse(Assert.Single(refused.Headers.GetValues("Retry-After")));
            Assert.InRange(retryAfter, 1, 60);
            Assert.Equal("application/problem+json", refused.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
            Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Too many requests", body.RootElement.GetProperty("title").GetString());
        }

        [Fact]
        public async Task Health_IsNeverLimited()
        {
            using var factory = CreateFactory(reads: 1, writes: 1);
            var client = factory.CreateClient();

            for (var i = 0; i < 5; i++)
            {
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Ct)).StatusCode);
            }
        }

        [Fact]
        public async Task Writes_HaveTheirOwnLimit()
        {
            using var factory = CreateFactory(reads: 100, writes: 2);
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);

            // Reads with the same key are counted separately.
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Read("key-one"), Ct)).StatusCode);
        }

        [Fact]
        public async Task EachKey_HasItsOwnCount()
        {
            using var factory = CreateFactory(reads: null, writes: 1);
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-two"), Ct)).StatusCode);
        }

        [Fact]
        public async Task WrongKeys_CountAgainstTheAddress_SoKeysCantBeGuessedQuickly()
        {
            using var factory = CreateFactory(reads: null, writes: 2);
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Rename("guess-1"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Rename(null), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Rename("guess-3"), Ct)).StatusCode);

            // A client with a valid key is counted by its name, so it isn't held up.
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
        }

        [Fact]
        public async Task ReadsWithoutAValidKey_HaveTheLowerLimitToo()
        {
            // Otherwise keys could be guessed faster by trying them on reads.
            using var factory = CreateFactory(reads: 100, writes: 2);
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Read("guess-1"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Read(), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Read("guess-3"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Read("key-one"), Ct)).StatusCode);
        }

        [Fact]
        public async Task Zero_TurnsALimitOff()
        {
            using var factory = CreateFactory(reads: 0, writes: 0);
            var client = factory.CreateClient();

            for (var i = 0; i < 20; i++)
            {
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Read("key-one"), Ct)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Rename("key-one"), Ct)).StatusCode);
            }
        }

        [Fact]
        public async Task OldEndpoints_AreLimitedToo()
        {
            using var factory = CreateFactory(reads: 1, writes: null);
            var client = factory.CreateClient();

            client.DefaultRequestHeaders.Add(ApiKeyAuthenticationHandler.HeaderName, "key-one");

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/GetAllAccounts", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/accounts", Ct)).StatusCode);
        }
    }
}
