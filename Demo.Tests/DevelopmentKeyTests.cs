using Demo.Services.Repository;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace Demo.Tests
{
    // The development key is published in the repository, so only the Development environment accepts it.
    public class DevelopmentKeyTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly FakeAccountRepository _repository = new();

        // An app in this environment whose only configured key is value, under the name "local-dev".
        private WebApplicationFactory<Program> CreateFactory(string environment, string value) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Authentication:ApiKeys:local-dev"] = value,
                    ["Database:Provider"] = "InMemory",
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(_repository);
                });
            });

        private static Task<HttpResponseMessage> Rename(WebApplicationFactory<Program> factory, string key)
        {
            var request = new HttpRequestMessage(HttpMethod.Patch, "/accounts/by-snam/TST001")
            {
                Content = JsonContent.Create(new { accountName = "Joyful" }),
            };
            request.Headers.Add(ApiKeyAuthenticationHandler.HeaderName, key);
            return factory.CreateClient().SendAsync(request, Ct);
        }

        public static TheoryData<string> DevelopmentKeySettings => new()
        {
            ApiKeyAuthenticationHandler.DevelopmentKey,
            ApiKeyAuthenticationHandler.HashForConfiguration(ApiKeyAuthenticationHandler.DevelopmentKey),
        };

        [Theory]
        [MemberData(nameof(DevelopmentKeySettings))]
        public async Task OutsideDevelopment_TheDevelopmentKeyIsRefused(string setting)
        {
            using var factory = CreateFactory("Production", setting);

            var response = await Rename(factory, ApiKeyAuthenticationHandler.DevelopmentKey);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Empty(_repository.Changes);
        }

        [Theory]
        [MemberData(nameof(DevelopmentKeySettings))]
        public async Task InDevelopment_TheDevelopmentKeyWorks(string setting)
        {
            using var factory = CreateFactory("Development", setting);

            var response = await Rename(factory, ApiKeyAuthenticationHandler.DevelopmentKey);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("local-dev", Assert.Single(_repository.Changes).ChangedBy);
        }

        [Fact]
        public async Task OutsideDevelopment_OtherKeysStillWork()
        {
            using var factory = CreateFactory("Production", "a-key-of-my-own");

            var response = await Rename(factory, "a-key-of-my-own");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public void TheDevelopmentSettingsFile_IsNotPublished()
        {
            var project = XDocument.Load(Path.Combine(RepositoryRoot(), "Demo", "Demo.csproj"));

            Assert.Contains(project.Descendants("Content"), item =>
                (string)item.Attribute("Update") == "appsettings.Development.json"
                && (string)item.Attribute("CopyToPublishDirectory") == "Never");
        }

        // A web.config that sets ASPNETCORE_ENVIRONMENT would be published with the app, and IIS would
        // then run it in Development: developer error pages, the Scalar page and the development key.
        [Fact]
        public void NoWebConfig_SetsTheEnvironment()
        {
            var webConfig = Path.Combine(RepositoryRoot(), "Demo", "web.config");

            Assert.True(!File.Exists(webConfig) || !File.ReadAllText(webConfig).Contains("ASPNETCORE_ENVIRONMENT"),
                "Demo/web.config sets ASPNETCORE_ENVIRONMENT; set it on the server instead.");
        }

        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(System.AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Demo.sln")))
            {
                directory = directory.Parent;
            }
            return directory?.FullName ?? throw new DirectoryNotFoundException("Demo.sln not found above the test binaries.");
        }
    }
}
