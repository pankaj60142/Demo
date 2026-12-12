using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    public class HealthCheckTests
    {
        private static WebApplicationFactory<Program> CreateFactory(Dictionary<string, string> settings) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
            });

        [Fact]
        public async Task InMemoryDatabase_IsHealthy()
        {
            using var factory = CreateFactory(new() { ["Database:Provider"] = "InMemory" });

            var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task UnreachableSqlServer_IsUnhealthy()
        {
            // Nothing listens on port 1, so the connection fails straight away.
            using var factory = CreateFactory(new()
            {
                ["Database:Provider"] = "SqlServer",
                ["ConnectionStrings:DemoConnection"] = "Server=127.0.0.1,1;Database=Demo;User Id=x;Password=x;Connect Timeout=2;TrustServerCertificate=True;",
            });

            var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }
}
