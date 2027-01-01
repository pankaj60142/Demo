using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Demo
{
    // Marks an endpoint as deprecated. Every response from it, errors included, then says so in headers
    // that clients and tools can act on:
    //
    //   Deprecation: @1797033600                                  (RFC 9745: since when, in Unix time)
    //   Link: </accounts>; rel="successor-version",                (what to use instead)
    //         <https://github.com/.../README.md#account-deprecated>; rel="deprecation"; type="text/html"
    //   Sunset: Wed, 30 Jun 2027 00:00:00 GMT                      (RFC 8594: only if Deprecation:Sunset is set)
    //
    // In the successor, {name} is replaced with the request's query value of that name.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
    public sealed class DeprecatedEndpointAttribute(string successor) : Attribute
    {
        public string Successor { get; } = successor;
    }

    public static partial class Deprecation
    {
        // When the /Account endpoints were deprecated (the /accounts API was released): 2026-12-12 UTC.
        public static readonly DateTimeOffset Since = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

        // Optional date after which the deprecated endpoints may be removed, for example "2027-06-30".
        public const string SunsetSetting = "Deprecation:Sunset";

        public const string DocumentationUrl = "https://github.com/pankaj60142/Demo/blob/master/README.md#account-deprecated";

        public static IApplicationBuilder UseDeprecationHeaders(this IApplicationBuilder app) =>
            app.Use(async (context, next) =>
            {
                var deprecated = context.GetEndpoint()?.Metadata.GetMetadata<DeprecatedEndpointAttribute>();
                if (deprecated is null)
                {
                    await next(context);
                    return;
                }

                var successor = context.Request.PathBase + Successor(deprecated.Successor, context.Request.Query);
                AddHeaders(context, successor);
                await next(context);

                // Logged afterwards, when authentication has said which API key it was. Requests over the
                // rate limit aren't logged here, so a flood of them can't fill the logs.
                if (context.Response.StatusCode != StatusCodes.Status429TooManyRequests)
                {
                    context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Deprecation))
                        .LogInformation("Deprecated endpoint {Method} {Path} called by {Client}; it is replaced by {Successor}.",
                            context.Request.Method, context.Request.Path, RateLimiting.ClientOf(context), deprecated.Successor); // without the request's values
                }
            });

        private static void AddHeaders(HttpContext context, string successor)
        {
            var headers = context.Response.Headers;
            headers["Deprecation"] = "@" + Since.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            headers.Append("Link", $"<{successor}>; rel=\"successor-version\"");
            headers.Append("Link", $"<{DocumentationUrl}>; rel=\"deprecation\"; type=\"text/html\"");

            var sunset = Sunset(context.RequestServices.GetRequiredService<IConfiguration>());
            if (sunset is not null)
            {
                headers["Sunset"] = sunset.Value.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        // The Deprecation:Sunset setting as a UTC date, or null when it's missing or not a date.
        public static DateTimeOffset? Sunset(IConfiguration configuration) =>
            DateTimeOffset.TryParse(configuration[SunsetSetting], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                ? date
                : null;

        private static string Successor(string template, IQueryCollection query) =>
            Placeholder().Replace(template, m => Uri.EscapeDataString(query[m.Groups[1].Value].ToString().Trim()));

        [GeneratedRegex(@"\{(\w+)\}")]
        private static partial Regex Placeholder();
    }
}
