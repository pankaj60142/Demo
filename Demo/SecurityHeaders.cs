using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using System.Threading.Tasks;

namespace Demo
{
    // Hardening that applies to every request: headers that tell browsers to be strict with the
    // responses, and a limit on how much a client can send.
    public static class SecurityHeaders
    {
        // The largest valid body, a new account with a 240-character name, is a few KB at most even when every
        // character is escaped. The servers' own default is 30 MB.
        public const int MaxRequestBodyBytes = 64 * 1024;

        public static IServiceCollection AddDemoRequestLimits(this IServiceCollection services)
        {
            services.Configure<KestrelServerOptions>(options =>
            {
                options.AddServerHeader = false; // don't tell everyone which server this is
                options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
            });
            services.Configure<IISServerOptions>(options => options.MaxRequestBodySize = MaxRequestBodyBytes);
            return services;
        }

        public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
            app.Use((context, next) =>
            {
                // Added as the response starts, because the error handler clears headers set earlier.
                context.Response.OnStarting(() =>
                {
                    var headers = context.Response.Headers;
                    headers.XContentTypeOptions = "nosniff";       // use the Content-Type as sent, don't guess
                    headers.XFrameOptions = "DENY";                // no other site can show these pages in a frame
                    headers["Referrer-Policy"] = "no-referrer";    // don't pass URLs, which can hold account names, to other sites
                    if (context.User.Identity?.IsAuthenticated == true)
                    {
                        headers.CacheControl = "no-store";         // answers to a request with an API key aren't kept by caches
                    }
                    return Task.CompletedTask;
                });
                return next(context);
            });
    }
}
