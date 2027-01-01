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
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // The old /Account endpoints say they're deprecated, and what replaces them, in response headers.
    public class DeprecationTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private static WebApplicationFactory<Program> CreateFactory(string sunset = null) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseTestApiKey();
                if (sunset is not null)
                {
                    builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
                    {
                        [Deprecation.SunsetSetting] = sunset,
                    }));
                }
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(new FakeAccountRepository());
                });
            });

        private static string[] Links(HttpResponseMessage response) =>
            response.Headers.TryGetValues("Link", out var values) ? values.ToArray() : [];

        [Theory]
        [InlineData("GET", "/Account/GetAllAccounts", "/accounts")]
        [InlineData("GET", "/Account/GetAccount?searchParameter=Happy", "/accounts/search?term=Happy")]
        [InlineData("GET", "/Account/GetAccount?searchParameter=a%20b%26c", "/accounts/search?term=a%20b%26c")]
        [InlineData("PUT", "/Account/UpdateAccount?snam=TST001&newAccountName=Happy", "/accounts/by-snam/TST001")]
        public async Task OldEndpoints_SayTheyAreDeprecated(string method, string url, string successor)
        {
            using var factory = CreateFactory();

            var response = await factory.CreateClientWithApiKey().SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Ct);

            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal("@1797033600", Assert.Single(response.Headers.GetValues("Deprecation"))); // 2026-12-12 UTC
            Assert.Contains($"<{successor}>; rel=\"successor-version\"", Links(response));
            Assert.Contains($"<{Deprecation.DocumentationUrl}>; rel=\"deprecation\"; type=\"text/html\"", Links(response));
            Assert.Equal("Wed, 30 Jun 2027 00:00:00 GMT", Assert.Single(response.Headers.GetValues("Sunset"))); // from appsettings.json
        }

        [Fact]
        public async Task ErrorResponses_AreMarkedToo()
        {
            using var factory = CreateFactory();

            var notFound = await factory.CreateClientWithApiKey().GetAsync("/Account/GetAccount?searchParameter=nobody", Ct);
            var noKey = await factory.CreateClient().PutAsync("/Account/UpdateAccount?snam=TST001&newAccountName=X", null, Ct);

            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
            Assert.True(notFound.Headers.Contains("Deprecation"));
            Assert.True(noKey.Headers.Contains("Deprecation"));
        }

        [Theory]
        [InlineData("/accounts")]
        [InlineData("/accounts/1")]
        [InlineData("/health")]
        public async Task CurrentEndpoints_AreNotMarked(string url)
        {
            using var factory = CreateFactory(sunset: "2027-06-30");

            var response = await factory.CreateClientWithApiKey().GetAsync(url, Ct);

            Assert.False(response.Headers.Contains("Deprecation"));
            Assert.False(response.Headers.Contains("Sunset"));
            Assert.DoesNotContain(Links(response), l => l.Contains("successor-version"));
        }

        [Fact]
        public async Task Sunset_IsSentWhenConfigured()
        {
            using var factory = CreateFactory(sunset: "2027-06-30");

            var response = await factory.CreateClientWithApiKey().GetAsync("/Account/GetAllAccounts", Ct);

            Assert.Equal("Wed, 30 Jun 2027 00:00:00 GMT", Assert.Single(response.Headers.GetValues("Sunset")));
        }

        [Fact]
        public async Task Sunset_ThatIsCleared_IsLeftOut()
        {
            using var factory = CreateFactory(sunset: "");

            var response = await factory.CreateClientWithApiKey().GetAsync("/Account/GetAllAccounts", Ct);

            Assert.True(response.Headers.Contains("Deprecation"));
            Assert.False(response.Headers.Contains("Sunset"));
        }

        [Fact]
        public async Task Sunset_ThatIsNotADate_IsLeftOut()
        {
            using var factory = CreateFactory(sunset: "next summer");

            var response = await factory.CreateClientWithApiKey().GetAsync("/Account/GetAllAccounts", Ct);

            Assert.True(response.Headers.Contains("Deprecation"));
            Assert.False(response.Headers.Contains("Sunset"));
        }
    }
}
