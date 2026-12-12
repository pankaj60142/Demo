using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

namespace Demo
{
    // API key authentication: clients send one of the keys listed in Authentication:ApiKeys
    // in the X-Api-Key header. Endpoints marked [Authorize] (the ones that change accounts,
    // and the audit trail) need it; everything else stays open.
    //
    // Keys can be named, and the name is what the audit trail records:
    //   "ApiKeys": { "billing-app": "<key>", "reports": "<key>" }
    // Keys in a list ("ApiKeys": [ "<key>" ]) are named after their position: ApiKeys:0, ApiKeys:1...
    public class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "ApiKey";
        public const string HeaderName = "X-Api-Key";
        public const string KeysSetting = "Authentication:ApiKeys";

        private readonly IConfiguration _configuration;

        public ApiKeyAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
            IConfiguration configuration)
            : base(options, logger, encoder)
        {
            _configuration = configuration;
        }

        public record ConfiguredKey(string Name, string Key);

        // The keys are read on every request, so a key added to or removed from the
        // configuration (for example appsettings.json) takes effect without a restart.
        public static ConfiguredKey[] ConfiguredKeys(IConfiguration configuration) =>
            configuration.GetSection(KeysSetting).GetChildren()
                .Select(k => new ConfiguredKey(ClientName(k.Key), k.Value?.Trim()))
                .Where(k => !string.IsNullOrEmpty(k.Key))
                .ToArray();

        // A list entry is named after its position; a named entry keeps its name, shortened to fit the audit trail.
        private static string ClientName(string configKey)
        {
            var name = int.TryParse(configKey, out _) ? $"ApiKeys:{configKey}" : configKey.Trim();
            return name.Length <= AccountChange.ChangedByMaxLength ? name : name[..AccountChange.ChangedByMaxLength];
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(HeaderName, out var values))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var sent = values.ToString();
            // Checks every key (not stopping at a match), so the time taken doesn't reveal which one matched.
            var match = ConfiguredKeys(_configuration).Where(k => SameKey(sent, k.Key)).ToList().FirstOrDefault();
            if (match is null)
            {
                Logger.LogWarning("Rejected a request to {Path} with an unknown API key.", Request.Path);
                return Task.FromResult(AuthenticateResult.Fail("Unknown API key."));
            }

            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, match.Name) }, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }

        // 401 with a problem-details body saying what's needed.
        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.Headers.WWWAuthenticate = $"{SchemeName} header=\"{HeaderName}\"";
            var sentKey = Request.Headers.ContainsKey(HeaderName);
            await Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = sentKey ? "Unknown API key." : "API key required.",
                Detail = $"Send a valid API key in the {HeaderName} header to change accounts or read their history.",
            }, options: null, contentType: "application/problem+json");
        }

        // Compares hashes so the time taken doesn't reveal how much of a key matched, or its length.
        private static bool SameKey(string sent, string expected) =>
            CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(sent)),
                SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
    }
}
