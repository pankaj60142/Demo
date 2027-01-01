using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Globalization;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace Demo
{
    // Limits how many requests each client can make per minute, so one busy or broken client
    // can't crowd out the others or guess API keys quickly.
    //
    // Two limits, from the RateLimiting section (0 turns one off):
    //   ReadsPerMinute   reading accounts (GET) with a valid API key, and anything that needs no key (default 600)
    //   WritesPerMinute  changing accounts, and every request for accounts without a valid key, so keys
    //                    can't be guessed any faster by trying them on reads (default 120)
    // A client is its API key's name when it sends a valid key, otherwise its IP address.
    // /health is never limited. Over the limit, the API answers 429 with Retry-After.
    public static class RateLimiting
    {
        public const string Section = "RateLimiting";
        public const int DefaultReadsPerMinute = 600;
        public const int DefaultWritesPerMinute = 120;

        public static IServiceCollection AddDemoRateLimiting(this IServiceCollection services) =>
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(Partition);
                options.OnRejected = OnRejectedAsync;
            });

        private static RateLimitPartition<string> Partition(HttpContext context)
        {
            if (context.Request.Path.StartsWithSegments("/health"))
            {
                return RateLimitPartition.GetNoLimiter("health");
            }

            var metadata = context.GetEndpoint()?.Metadata;
            var needsKey = metadata?.GetMetadata<IAuthorizeData>() is not null && metadata.GetMetadata<IAllowAnonymous>() is null;
            var isRead = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method);
            var isWrite = needsKey && !(isRead && context.User.Identity?.IsAuthenticated == true);
            var (kind, defaultLimit) = isWrite ? ("Writes", DefaultWritesPerMinute) : ("Reads", DefaultReadsPerMinute);

            // Read on each request, so a changed setting applies to new partitions without a restart.
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var limit = configuration.GetValue<int?>($"{Section}:{kind}PerMinute") ?? defaultLimit;
            if (limit <= 0)
            {
                return RateLimitPartition.GetNoLimiter("unlimited");
            }

            // The limit is part of the key so that changing it starts a fresh count.
            return RateLimitPartition.GetFixedWindowLimiter($"{kind}|{limit}|{ClientOf(context)}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
        }

        // The API key's name, or the IP address for requests without a valid key.
        public static string ClientOf(HttpContext context) =>
            context.User.Identity?.IsAuthenticated == true
                ? "key:" + context.User.Identity.Name
                : "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

        private static async ValueTask OnRejectedAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
        {
            var context = rejected.HttpContext;
            var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
                : 60;
            context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);

            var client = ClientOf(context);
            if (context.RequestServices.GetRequiredService<LogThrottle>().ShouldLog("rate limit", client))
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimiting))
                    .LogWarning("Too many requests from {Client}: refused {Method} {Path}. More refusals in the next minute aren't logged.",
                        client, context.Request.Method, context.Request.Path);
            }

            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = $"This client has made too many requests. Try again in {retryAfter} seconds.",
            }, options: null, contentType: "application/problem+json", cancellationToken);
        }
    }
}
