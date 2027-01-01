using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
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
    // in the X-Api-Key header. Controllers marked [Authorize] (every endpoint that reads or
    // changes accounts) need it; /health, and in Development /scalar and /openapi, stay open.
    //
    // Keys can be named, and the name is what the audit trail records:
    //   "ApiKeys": { "billing-app": "<key>", "reports": "<key>" }
    // Keys in a list ("ApiKeys": [ "<key>" ]) are named after their position: ApiKeys:0, ApiKeys:1...
    //
    // A key can be stored as its SHA-256 hash instead, so the configuration doesn't hold a working key:
    //   "ApiKeys": { "billing-app": "sha256:<64 hex digits>" }
    //
    // The development key (DevelopmentKey) is published in the repository, so it only works in the
    // Development environment: anywhere else it is refused, however it is configured.
    public class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "ApiKey";
        public const string HeaderName = "X-Api-Key";
        public const string KeysSetting = "Authentication:ApiKeys";

        // The key in appsettings.Development.json, compose.yaml and the README's examples.
        public const string DevelopmentKey = "local-dev-api-key";

        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly LogThrottle _logThrottle;

        public ApiKeyAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
            IConfiguration configuration, IHostEnvironment environment, LogThrottle logThrottle)
            : base(options, logger, encoder)
        {
            _configuration = configuration;
            _environment = environment;
            _logThrottle = logThrottle;
        }

        public const string HashPrefix = "sha256:";

        // Hash is the SHA-256 of the key. IsHashed: the configuration held the hash, not the key.
        // Hash is null when a "sha256:" value isn't 64 hex digits; such a key never matches.
        public record ConfiguredKey(string Name, byte[] Hash, bool IsHashed)
        {
            public bool IsValid => Hash is not null;

            // The published development key, written as itself or as its hash.
            public bool IsDevelopmentKey => IsValid && CryptographicOperations.FixedTimeEquals(Hash, DevelopmentKeyHash);
        }

        private static readonly byte[] DevelopmentKeyHash = Sha256(DevelopmentKey);

        // The configured keys that this environment accepts: all of them in Development,
        // and all but the development key anywhere else.
        public static ConfiguredKey[] AcceptedKeys(IConfiguration configuration, IHostEnvironment environment) =>
            ConfiguredKeys(configuration).Where(k => !k.IsDevelopmentKey || environment.IsDevelopment()).ToArray();

        // The keys are read on every request, so a key added to or removed from the
        // configuration (for example appsettings.json) takes effect without a restart.
        public static ConfiguredKey[] ConfiguredKeys(IConfiguration configuration) =>
            configuration.GetSection(KeysSetting).GetChildren()
                .Select(k => (Name: ClientName(k.Key), Value: k.Value?.Trim()))
                .Where(k => !string.IsNullOrEmpty(k.Value))
                .Select(k => k.Value.StartsWith(HashPrefix, StringComparison.OrdinalIgnoreCase)
                    ? new ConfiguredKey(k.Name, ParseHash(k.Value[HashPrefix.Length..]), IsHashed: true)
                    : new ConfiguredKey(k.Name, Sha256(k.Value), IsHashed: false))
                .ToArray();

        // The value to put in the configuration for a key: "sha256:" and its SHA-256 in lowercase hex.
        public static string HashForConfiguration(string key) =>
            HashPrefix + Convert.ToHexStringLower(Sha256(key));

        private static byte[] Sha256(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

        private static byte[] ParseHash(string hex) =>
            hex.Length == 64 && hex.All(Uri.IsHexDigit) ? Convert.FromHexString(hex) : null;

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

            var sentHash = Sha256(values.ToString());
            // Checks every key (not stopping at a match), so the time taken doesn't reveal which one matched.
            var match = AcceptedKeys(_configuration, _environment).Where(k => SameHash(sentHash, k.Hash)).ToList().FirstOrDefault();
            if (match is null)
            {
                var client = RateLimiting.ClientOf(Context);
                if (_logThrottle.ShouldLog("unknown key", client))
                {
                    Logger.LogWarning("Rejected a request to {Path} with an unknown API key from {Client}. More of these in the next minute aren't logged.",
                        Request.Path, client);
                }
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
                Detail = $"Send a valid API key in the {HeaderName} header to read or change accounts.",
            }, options: null, contentType: "application/problem+json");
        }

        // Compares hashes, which are always the same length, in constant time: the time taken doesn't
        // reveal how much of a key matched, or its length.
        private static bool SameHash(byte[] sent, byte[] expected) =>
            expected is not null && CryptographicOperations.FixedTimeEquals(sent, expected);
    }
}
