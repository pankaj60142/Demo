using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Demo
{
    // Logs one line for each request: what was asked, the answer, how long it took and who asked
    // (the API key's name or the IP address). The query string isn't logged, since it can hold account
    // names, and neither is the key itself.
    // Not logged: /health, which monitors call all the time, and 429 answers, which RateLimiting logs
    // once a minute for each client, so a flood of requests can't fill the Log table.
    public static class RequestLogging
    {
        public static IApplicationBuilder UseDemoRequestLogging(this IApplicationBuilder app)
        {
            var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RequestLogging));
            return app.Use(async (context, next) =>
            {
                var started = Stopwatch.GetTimestamp();
                await next(context);

                // Logged after the request, when the client is known and the answer is decided.
                var status = context.Response.StatusCode;
                if (status == StatusCodes.Status429TooManyRequests || context.Request.Path.StartsWithSegments("/health"))
                {
                    return;
                }
                logger.Log(status >= 500 ? LogLevel.Warning : LogLevel.Information,
                    "{Method} {Path} answered {Status} in {Milliseconds} ms for {Client}.",
                    context.Request.Method, context.Request.Path, status,
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, RateLimiting.ClientOf(context));
            });
        }
    }

    // Lets a warning about a client through once a minute, so a client that keeps being refused can't fill the logs.
    public sealed class LogThrottle(TimeProvider time)
    {
        // At most this many different warnings a minute, so an attacker with many addresses can't fill the
        // memory or the logs either.
        public const int MaxPerMinute = 1000;

        private readonly Lock _lock = new();
        private readonly HashSet<string> _logged = new();
        private DateTimeOffset _minuteEnds;

        // True the first time in a minute that this kind of warning is about this client.
        public bool ShouldLog(string kind, string client)
        {
            lock (_lock)
            {
                var now = time.GetUtcNow();
                if (now >= _minuteEnds)
                {
                    _logged.Clear();
                    _minuteEnds = now + TimeSpan.FromMinutes(1);
                }
                return _logged.Count < MaxPerMinute && _logged.Add($"{kind}|{client}");
            }
        }
    }
}
