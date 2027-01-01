using Demo.Services.Repository;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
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
    // Endpoints that read or change accounts need a key from Authentication:ApiKeys in X-Api-Key;
    // /health stays open.
    public class ApiKeyAuthenticationTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly FakeAccountRepository _repository = new();

        // keys: the configured Authentication:ApiKeys values (none when empty).
        private WebApplicationFactory<Program> CreateFactory(params string[] keys) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                    keys.Select((key, i) => new KeyValuePair<string, string>($"Authentication:ApiKeys:{i}", key))
                        // So /health doesn't look for SQL Server; the accounts come from the fake below.
                        .Append(new KeyValuePair<string, string>("Database:Provider", "InMemory"))));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(_repository);
                });
            });

        // Configures Authentication:ApiKeys from raw configuration entries, e.g. "billing-app" = "key".
        private WebApplicationFactory<Program> CreateFactory(Dictionary<string, string> keys) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                    keys.Select(k => new KeyValuePair<string, string>($"Authentication:ApiKeys:{k.Key}", k.Value))
                        .Append(new KeyValuePair<string, string>("Database:Provider", "InMemory"))));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(_repository);
                });
            });

        [Theory]
        [InlineData("billing-key", "billing-app")]
        [InlineData("reports-key", "reports")]
        [InlineData("listed-key", "ApiKeys:0")] // a key in a list is named after its position
        public async Task TheAuditTrailNamesTheKeyUsed(string key, string expectedName)
        {
            using var factory = CreateFactory(new Dictionary<string, string>
            {
                ["billing-app"] = "billing-key",
                ["reports"] = "reports-key",
                ["0"] = "listed-key",
            });

            var response = await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", key), Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(expectedName, Assert.Single(_repository.Changes).ChangedBy);
        }

        [Fact]
        public async Task LongKeyNames_AreShortenedToFitTheAuditTrail()
        {
            using var factory = CreateFactory(new Dictionary<string, string> { [new string('n', 150)] = "key-one" });

            await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", "key-one"), Ct);

            Assert.Equal(new string('n', AccountChange.ChangedByMaxLength), Assert.Single(_repository.Changes).ChangedBy);
        }

        // SHA-256 of "hashed-key".
        private const string HashedKeyHash = "a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d179260";

        [Theory]
        [InlineData("sha256:a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d179260")]
        [InlineData("SHA256:A4AE87B73FA5645E6AEE415A6F72BE4DCBD99D057A7B40CB1B867C181D179260")]
        [InlineData("  sha256:a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d179260  ")]
        public async Task HashedKey_AcceptsTheKey(string configured)
        {
            using var factory = CreateFactory(new Dictionary<string, string> { ["hashed-app"] = configured });

            var response = await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", "hashed-key"), Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("hashed-app", Assert.Single(_repository.Changes).ChangedBy);
        }

        [Theory]
        [InlineData("a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d179260")]                // the hash itself is not the key
        [InlineData("sha256:a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d179260")]
        [InlineData("Hashed-key")]          // case-sensitive
        [InlineData("")]
        public async Task HashedKey_RejectsAnythingElse(string sent)
        {
            using var factory = CreateFactory(new Dictionary<string, string> { ["hashed-app"] = "sha256:" + HashedKeyHash });

            var response = await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", sent), Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            AssertNothingChanged();
        }

        [Theory]
        [InlineData("sha256:")]
        [InlineData("sha256:abc")]
        [InlineData("sha256:a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d17926z")]   // not hex
        [InlineData("sha256:a4ae87b73fa5645e6aee415a6f72be4dcbd99d057a7b40cb1b867c181d17926000")]       // too long
        public async Task MalformedHash_NeverMatches(string configured)
        {
            using var factory = CreateFactory(new Dictionary<string, string> { ["broken"] = configured });

            foreach (var sent in new[] { "hashed-key", configured, configured.Substring(7), "" })
            {
                var response = await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", sent), Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            AssertNothingChanged();
        }

        [Fact]
        public async Task HashedAndPlainKeys_WorkSideBySide()
        {
            using var factory = CreateFactory(new Dictionary<string, string>
            {
                ["hashed-app"] = "sha256:" + HashedKeyHash,
                ["plain-app"] = "plain-key",
            });
            var client = factory.CreateClient();

            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request("PATCH", "/accounts/by-snam/TST001", "hashed-key"), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request("PATCH", "/accounts/by-snam/TST002", "plain-key"), Ct)).StatusCode);
            Assert.Equal(new[] { "hashed-app", "plain-app" }, _repository.Changes.Select(c => c.ChangedBy));
        }

        [Fact]
        public void HashForConfiguration_IsSha256InLowercaseHex()
        {
            // The standard SHA-256 test value for "abc".
            Assert.Equal("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                ApiKeyAuthenticationHandler.HashForConfiguration("abc"));
        }

        public static TheoryData<string, string> AccountRequests => new()
        {
            { "POST", "/accounts" },
            { "PATCH", "/accounts/by-snam/TST001" },
            { "DELETE", "/accounts/by-snam/TST001" },
            { "PATCH", "/accounts/1" },
            { "DELETE", "/accounts/1" },
            { "PUT", "/Account/UpdateAccount?newAccountName=Joyful&snam=TST001" },
            { "GET", "/accounts/changes" },
            { "GET", "/accounts" },
            { "GET", "/accounts?search=Happy&page=1" },
            { "GET", "/accounts/1" },
            { "GET", "/accounts/by-snam/TST001" },
            { "GET", "/accounts/search?term=Happy" },
            { "GET", "/Account/GetAllAccounts" },
            { "GET", "/Account/GetAccount?searchParameter=Happy" },
        };

        private static HttpRequestMessage Request(string method, string url, string apiKey = null)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method is "POST" or "PATCH")
            {
                request.Content = JsonContent.Create(new { accountName = "Joyful", snam = "TST004" });
            }
            if (apiKey is not null)
            {
                request.Headers.Add("X-Api-Key", apiKey);
            }
            return request;
        }

        [Theory]
        [InlineData("/accounts")]
        [InlineData("/accounts/1")]
        [InlineData("/accounts/by-snam/TST001")]
        [InlineData("/accounts/search?term=Happy")]
        [InlineData("/Account/GetAllAccounts")]
        [InlineData("/Account/GetAccount?searchParameter=Happy")]
        public async Task Read_WithAKey_Works(string url)
        {
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().SendAsync(Request("GET", url, "key-one"), Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("TST001", await response.Content.ReadAsStringAsync(Ct));
        }

        private void AssertNothingChanged()
        {
            Assert.Equal(new[] { "Happy", "Lucky", "Good" }, _repository.Accounts.Select(a => a.AccountName));
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Theory]
        [MemberData(nameof(AccountRequests))]
        public async Task Request_WithoutKey_Returns401AndChangesNothing(string method, string url)
        {
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().SendAsync(Request(method, url), Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("ApiKey header=\"X-Api-Key\"", response.Headers.WwwAuthenticate.ToString());
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("API key required.", doc.RootElement.GetProperty("title").GetString());
            AssertNothingChanged();
        }

        [Theory]
        [MemberData(nameof(AccountRequests))]
        public async Task Request_WithWrongKey_Returns401AndChangesNothing(string method, string url)
        {
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().SendAsync(Request(method, url, "key-two"), Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("Unknown API key.", doc.RootElement.GetProperty("title").GetString());
            AssertNothingChanged();
        }

        [Theory]
        [InlineData("KEY-ONE")]       // keys are case-sensitive
        [InlineData("key-on")]        // a prefix isn't enough
        [InlineData("key-one-extra")]
        [InlineData("")]
        public async Task Request_WithAlmostRightKey_Returns401(string key)
        {
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().SendAsync(Request("DELETE", "/accounts/by-snam/TST001", key), Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            AssertNothingChanged();
        }

        [Theory]
        [InlineData("key-one")]
        [InlineData("key-two")]
        public async Task Request_WithAnyConfiguredKey_Works(string key)
        {
            using var factory = CreateFactory("key-one", "key-two");

            var response = await factory.CreateClient().SendAsync(Request("PATCH", "/accounts/by-snam/TST001", key), Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Joyful", _repository.Accounts[0].AccountName);
        }

        [Theory]
        [MemberData(nameof(AccountRequests))]
        public async Task Request_WhenNoKeysAreConfigured_IsRefused(string method, string url)
        {
            // No keys (or only blank ones) means nobody can read or change accounts, rather than everybody.
            using var factory = CreateFactory("", "  ");

            var response = await factory.CreateClient().SendAsync(Request(method, url, ""), Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            AssertNothingChanged();
        }

        [Fact]
        public async Task Request_WithoutKey_IsRefusedBeforeValidation()
        {
            // An invalid body from an unauthenticated client gets 401, not a 400 describing the rules.
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().PostAsJsonAsync("/accounts", new { accountName = "", snam = "" }, Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Health_NeedsNoKey()
        {
            using var factory = CreateFactory("key-one");

            var response = await factory.CreateClient().GetAsync("/health", Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // So an endpoint added later can't be left open by mistake.
        [Fact]
        public void EveryControllerEndpoint_NeedsAKey()
        {
            using var factory = CreateFactory("key-one");
            var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null).ToList();

            Assert.NotEmpty(endpoints);
            Assert.All(endpoints, e =>
            {
                Assert.NotNull(e.Metadata.GetMetadata<IAuthorizeData>());
                Assert.Null(e.Metadata.GetMetadata<IAllowAnonymous>());
            });
        }
    }
}
