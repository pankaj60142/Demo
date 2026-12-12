using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Net.Http;

namespace Demo.Tests
{
    // The API key the test apps accept, and helpers to configure and send it.
    public static class TestApiKey
    {
        public const string Value = "test-api-key";

        // The key's name, which the audit trail records as ChangedBy.
        public const string ClientName = "test-client";

        // Makes the app accept Value (and only Value) in the X-Api-Key header.
        public static IWebHostBuilder UseTestApiKey(this IWebHostBuilder builder) =>
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                [ApiKeyAuthenticationHandler.KeysSetting + ":" + ClientName] = Value,
            }));

        // A client that sends Value with every request.
        public static HttpClient CreateClientWithApiKey<T>(this WebApplicationFactory<T> factory) where T : class
        {
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Add(ApiKeyAuthenticationHandler.HeaderName, Value);
            return client;
        }
    }
}
