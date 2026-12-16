using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Net;

namespace Demo
{
    // Behind a reverse proxy or load balancer, every request comes from the proxy's address. The proxy
    // puts the client's address in X-Forwarded-For, but anyone can send that header, so the API only
    // reads it from the proxies listed in the ForwardedHeaders section:
    //   KnownProxies   addresses, for example [ "10.0.0.5" ]
    //   KnownNetworks  networks in CIDR notation, for example [ "10.0.0.0/24" ]
    // With neither, X-Forwarded-For is ignored. The client's address is then what the rate limits count by.
    public static class ForwardedHeaders
    {
        public const string Section = "ForwardedHeaders";

        // Reads X-Forwarded-For and X-Forwarded-Proto from the configured proxies; does nothing when none are configured.
        // Invalid entries stop the app at startup, so a typo can't silently turn the feature off.
        public static IApplicationBuilder UseDemoForwardedHeaders(this IApplicationBuilder app, IConfiguration configuration, ILogger logger)
        {
            var proxies = Values(configuration, "KnownProxies").Select(p => ParseAddress(p)).ToArray();
            var networks = Values(configuration, "KnownNetworks").Select(n => ParseNetwork(n)).ToArray();
            if (proxies.Length == 0 && networks.Length == 0)
            {
                return app;
            }

            var options = new ForwardedHeadersOptions
            {
                ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                                   | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
                // Follows a chain of trusted proxies, and stops at the first address that isn't one,
                // so a client can't add addresses of its own.
                ForwardLimit = null,
            };
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in proxies) options.KnownProxies.Add(proxy);
            foreach (var network in networks) options.KnownIPNetworks.Add(network);

            logger.LogInformation("Reading X-Forwarded-For from {Proxies}.",
                string.Join(", ", proxies.Select(p => p.ToString()).Concat(networks.Select(n => n.ToString()))));
            return app.UseForwardedHeaders(options);
        }

        private static string[] Values(IConfiguration configuration, string name) =>
            configuration.GetSection($"{Section}:{name}").GetChildren()
                .Select(c => c.Value?.Trim())
                .Where(v => !string.IsNullOrEmpty(v))
                .ToArray();

        private static IPAddress ParseAddress(string value) =>
            IPAddress.TryParse(value, out var address)
                ? address
                : throw new InvalidOperationException($"{Section}:KnownProxies has \"{value}\", which isn't an IP address.");

        private static System.Net.IPNetwork ParseNetwork(string value) =>
            System.Net.IPNetwork.TryParse(value, out var network)
                ? network
                : throw new InvalidOperationException($"{Section}:KnownNetworks has \"{value}\", which isn't a network such as 10.0.0.0/24.");
    }
}
