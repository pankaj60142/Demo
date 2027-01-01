using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    public class OpenApiTests
    {
        // The in-memory database keeps these tests away from SQL Server (including log4net's Log table).
        private static WebApplicationFactory<Program> CreateFactory(string environment) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureAppConfiguration(config =>
                    config.AddInMemoryCollection(new Dictionary<string, string> { ["Database:Provider"] = "InMemory" }));
            });

        [Fact]
        public async Task Development_ServesOpenApiDocumentForAllEndpoints()
        {
            using var factory = CreateFactory("Development");
            var client = factory.CreateClient();

            var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal("Demo", doc.RootElement.GetProperty("info").GetProperty("title").GetString());
            var paths = doc.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).OrderBy(p => p, System.StringComparer.Ordinal).ToList();
            Assert.Equal(new[]
            {
                "/Account/GetAccount", "/Account/GetAllAccounts", "/Account/UpdateAccount",
                "/accounts", "/accounts/by-snam/{snam}", "/accounts/changes", "/accounts/search", "/accounts/{id}",
            }, paths);

            // The old endpoints are marked deprecated; the new ones aren't.
            foreach (var path in doc.RootElement.GetProperty("paths").EnumerateObject())
            {
                foreach (var operation in path.Value.EnumerateObject())
                {
                    var deprecated = operation.Value.TryGetProperty("deprecated", out var d) && d.GetBoolean();
                    Assert.Equal(path.Name.StartsWith("/Account/"), deprecated);
                    Assert.False(string.IsNullOrEmpty(operation.Value.GetProperty("summary").GetString()));
                }
            }

            var update = doc.RootElement.GetProperty("paths").GetProperty("/Account/UpdateAccount").GetProperty("put");
            var statusCodes = update.GetProperty("responses").EnumerateObject().Select(r => r.Name);
            Assert.Equal(new[] { "200", "204", "400", "401", "404", "500" }, statusCodes.OrderBy(c => c));

            string[] Responses(string path, string method) =>
                doc.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method)
                   .GetProperty("responses").EnumerateObject().Select(r => r.Name).OrderBy(c => c).ToArray();
            Assert.Equal(new[] { "201", "400", "401", "409", "500" }, Responses("/accounts", "post"));
            Assert.Equal(new[] { "204", "400", "401", "404", "412", "500" }, Responses("/accounts/by-snam/{snam}", "delete"));
            Assert.Equal(new[] { "200", "400", "401", "404", "412", "500" }, Responses("/accounts/by-snam/{snam}", "patch"));
            Assert.Equal(new[] { "200", "304", "400", "401", "404", "500" }, Responses("/accounts/by-snam/{snam}", "get"));
            Assert.Equal(new[] { "204", "400", "401", "404", "412", "500" }, Responses("/accounts/{id}", "delete"));
            Assert.Equal(new[] { "200", "400", "401", "404", "412", "500" }, Responses("/accounts/{id}", "patch"));

            // The API key scheme, and which operations need it.
            var scheme = doc.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
            Assert.Equal(("apiKey", "header", "X-Api-Key"),
                (scheme.GetProperty("type").GetString(), scheme.GetProperty("in").GetString(), scheme.GetProperty("name").GetString()));
            var needsKey = new List<string>();
            foreach (var path in doc.RootElement.GetProperty("paths").EnumerateObject())
            {
                foreach (var operation in path.Value.EnumerateObject())
                {
                    if (operation.Value.TryGetProperty("security", out var security))
                    {
                        Assert.True(security[0].TryGetProperty("ApiKey", out _));
                        needsKey.Add($"{operation.Name.ToUpperInvariant()} {path.Name}");
                    }
                }
            }
            Assert.Equal(new[]
            {
                "DELETE /accounts/by-snam/{snam}", "DELETE /accounts/{id}",
                "GET /Account/GetAccount", "GET /Account/GetAllAccounts",
                "GET /accounts", "GET /accounts/by-snam/{snam}", "GET /accounts/changes", "GET /accounts/search", "GET /accounts/{id}",
                "PATCH /accounts/by-snam/{snam}", "PATCH /accounts/{id}", "POST /accounts", "PUT /Account/UpdateAccount",
            }, needsKey.OrderBy(x => x, System.StringComparer.Ordinal));
        }

        [Fact]
        public async Task Development_ServesScalarPage()
        {
            using var factory = CreateFactory("Development");
            var client = factory.CreateClient();

            var response = await client.GetAsync("/scalar", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Demo API", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("/openapi/v1.json")]
        [InlineData("/scalar")]
        public async Task Production_DoesNotServeApiDocs(string url)
        {
            using var factory = CreateFactory("Production");
            var client = factory.CreateClient();

            var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
