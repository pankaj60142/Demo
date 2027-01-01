using Demo.Services.Repository;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // Behind a proxy, rate limits count by the client address in X-Forwarded-For, but only when
    // the request comes from a proxy listed in the ForwardedHeaders section.
    public class ForwardedHeadersTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        // The test server has no network connection, so this header sets the address a request comes from.
        private const string RemoteIpHeader = "X-Test-Remote-Ip";

        private sealed class RemoteIpFromHeader : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((context, nextMiddleware) =>
                {
                    if (context.Request.Headers.TryGetValue(RemoteIpHeader, out var ip))
                    {
                        context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                    }
                    return nextMiddleware(context);
                });
                next(app);
            };
        }

        // One request without a key a minute per client: it gets 401, and a second one from the same client gets 429.
        private static WebApplicationFactory<Program> CreateFactory(Dictionary<string, string> settings) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                settings["Database:Provider"] = "InMemory";
                settings["RateLimiting:WritesPerMinute"] = "1";
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton<IStartupFilter, RemoteIpFromHeader>();
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(new FakeAccountRepository());
                });
            });

        private static async Task<HttpStatusCode> Read(HttpClient client, string from, string forwardedFor)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/accounts");
            request.Headers.Add(RemoteIpHeader, from);
            if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
            return (await client.SendAsync(request, Ct)).StatusCode;
        }

        [Fact]
        public async Task WithoutKnownProxies_XForwardedForIsIgnored()
        {
            using var factory = CreateFactory(new());
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.1", "203.0.113.1"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Read(client, "10.0.0.1", "203.0.113.2"));
        }

        [Fact]
        public async Task FromAKnownProxy_EachClientHasItsOwnCount()
        {
            using var factory = CreateFactory(new() { ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.1" });
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.1", "203.0.113.1"));
            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.1", "203.0.113.2"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Read(client, "10.0.0.1", "203.0.113.1"));
        }

        [Fact]
        public async Task FromAKnownNetwork_EachClientHasItsOwnCount()
        {
            using var factory = CreateFactory(new() { ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/24" });
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.7", "203.0.113.1"));
            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.8", "203.0.113.2"));
        }

        [Fact]
        public async Task FromAnyoneElse_XForwardedForIsIgnored()
        {
            using var factory = CreateFactory(new() { ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.1" });
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "198.51.100.9", "203.0.113.1"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Read(client, "198.51.100.9", "203.0.113.2"));
        }

        [Fact]
        public async Task AClientCannotAddAddressesInFrontOfTheProxy()
        {
            using var factory = CreateFactory(new() { ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.1" });
            var client = factory.CreateClient();

            // The proxy appends the real client (203.0.113.1) to whatever the client sent.
            Assert.Equal(HttpStatusCode.Unauthorized, await Read(client, "10.0.0.1", "192.0.2.1, 203.0.113.1"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Read(client, "10.0.0.1", "192.0.2.2, 203.0.113.1"));
        }

        [Theory]
        [InlineData("ForwardedHeaders:KnownProxies:0", "not-an-address")]
        [InlineData("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/99")]
        public void AnInvalidEntry_StopsTheApp(string setting, string value)
        {
            using var factory = CreateFactory(new() { [setting] = value });

            var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains(value, error.ToString());
        }
    }
}
