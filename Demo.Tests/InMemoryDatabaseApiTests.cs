using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // Runs the real app with Database:Provider=InMemory (no fake repository swapped in).
    public class InMemoryDatabaseApiTests
    {
        private static WebApplicationFactory<Program> CreateFactory(string provider) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseTestApiKey();
                builder.ConfigureAppConfiguration(config =>
                    config.AddInMemoryCollection(new Dictionary<string, string> { ["Database:Provider"] = provider }));
            });

        [Fact]
        public async Task ServesSampleDataAndKeepsUpdatesBetweenRequests()
        {
            using var factory = CreateFactory("InMemory");
            var client = factory.CreateClientWithApiKey();
            var ct = TestContext.Current.CancellationToken;

            var all = await client.GetFromJsonAsync<List<Account>>("/Account/GetAllAccounts", ct);
            Assert.Equal(3, all.Count);

            var update = await client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, ct);
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);

            var account = await client.GetFromJsonAsync<Account>("/Account/GetAccount?searchParameter=TST001", ct);
            Assert.Equal("Joyful", account.AccountName);
        }

        [Fact]
        public void UnknownProvider_FailsAtStartup()
        {
            using var factory = CreateFactory("Oracle");

            var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClientWithApiKey());
            Assert.Contains("Unknown Database:Provider 'Oracle'", ex.ToString());
        }
    }
}
