using Demo;
using Demo.Services;
using Demo.Services.Queries;
using Demo.Services.Repository;
using Demo.Services.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

var builder = WebApplication.CreateBuilder(args);

// Logging: console and debug output, plus the Windows Event Log on Windows.
// log4net (file and Log table) is set up separately below, once the configuration is final.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();
if (OperatingSystem.IsWindows())
{
    builder.Logging.AddEventLog();
}
Log4NetLoggerProvider.AddTo(builder.Logging, builder.Environment); // and the log file and Log table, through log4net
builder.Services.AddSingleton<LogThrottle>();

// Database: "SqlServer" (default) or "InMemory", from Database:Provider in appsettings.json
// or the Database__Provider environment variable. The setting is read from the app's final
// configuration (when the repository is first needed), so test overrides apply too.
builder.Services.AddTransient<IDataContext, DataContext>();
builder.Services.AddSingleton<InMemoryAccountRepository>(); // one shared instance, so changes last while the app runs
builder.Services.AddTransient<IAccountRepository>(services =>
    DatabaseProvider.IsInMemory(services.GetRequiredService<IConfiguration>()["Database:Provider"])
        ? services.GetRequiredService<InMemoryAccountRepository>()
        : ActivatorUtilities.CreateInstance<AccountRepository>(services));
builder.Services.AddTransient<IAccountService, AccountService>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails(); // a problem-details body for errors no endpoint handles
builder.Services.AddDemoRequestLimits(); // largest request body (see SecurityHeaders.cs)

// API key authentication for the endpoints that change accounts (see ApiKeyAuthentication.cs).
// Keys come from Authentication:ApiKeys, for example the Authentication__ApiKeys__0 environment variable.
builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();

// Requests per minute for each client, from the RateLimiting section (see RateLimiting.cs).
builder.Services.AddDemoRateLimiting();

// Writes batched log4net entries to the Log table every few seconds and at shutdown.
builder.Services.AddHostedService<Log4NetFlushService>();

// GET /health: "Healthy" (200) or "Unhealthy" (503), including a database check.
// The database check's result is kept for a few seconds (HealthCheck:CacheSeconds), see DatabaseHealthCache.cs.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DatabaseHealthCache>();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: DatabaseHealthCache.CheckTimeout);

// Built-in OpenAPI document generation (served at /openapi/v1.json in Development).
builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info = new OpenApiInfo { Title = "Demo", Version = "v1" };
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ApiKeyAuthenticationHandler.SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ApiKeyAuthenticationHandler.HeaderName,
            Description = "Needed to create, rename or delete accounts.",
        };
        return Task.CompletedTask;
    });
    // Marks the endpoints that need the key, so the Scalar page sends it for them.
    options.AddOperationTransformer((operation, context, cancellationToken) =>
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>().Any())
        {
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(ApiKeyAuthenticationHandler.SchemeName, context.Document)] = new List<string>(),
            });
        }
        return Task.CompletedTask;
    });
});

var app = builder.Build();

// Checked here so an unknown Database:Provider stops the app at startup, not on the first request.
var useInMemoryDatabase = DatabaseProvider.IsInMemory(app.Configuration["Database:Provider"]);
Log4NetSetup.Configure(app.Environment, app.Configuration, useInMemoryDatabase);

// The client's address and scheme from X-Forwarded-For/-Proto, but only from the proxies listed
// in the ForwardedHeaders section (see ForwardedHeaders.cs). First, so everything after sees them.
app.UseDemoForwardedHeaders(app.Configuration, app.Logger);

app.UseDemoRequestLogging(); // one log line for each request
app.UseSecurityHeaders();
// In Development, WebApplication shows the developer exception page automatically.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(); // a plain 500 with no details of the error, which is logged
    app.UseHsts();             // tells browsers to use only HTTPS for this site (not sent over HTTP or for localhost)
}
app.UseHttpsRedirection();
app.UseDeprecationHeaders(); // Deprecation, Link and Sunset headers on the old /Account endpoints
app.UseAuthentication();
app.UseRateLimiter(); // after authentication, to count by key name; before authorization, so wrong keys count too
app.UseAuthorization();

var apiKeys = ApiKeyAuthenticationHandler.ConfiguredKeys(app.Configuration);
foreach (var key in apiKeys.Where(k => k.IsDevelopmentKey && !app.Environment.IsDevelopment()))
{
    app.Logger.LogError(
        "API key {Name} is the development key \"{DevelopmentKey}\", which is published in the repository, " +
        "so it is refused outside Development. Configure a key of your own instead.",
        key.Name, ApiKeyAuthenticationHandler.DevelopmentKey);
}
if (!ApiKeyAuthenticationHandler.AcceptedKeys(app.Configuration, app.Environment).Any(k => k.IsValid))
{
    app.Logger.LogWarning(
        "No API keys are configured ({Setting}), so accounts can't be created, renamed or deleted. " +
        "Add one, for example with the Authentication__ApiKeys__my_app environment variable.",
        ApiKeyAuthenticationHandler.KeysSetting);
}
foreach (var key in apiKeys.Where(k => !k.IsValid))
{
    app.Logger.LogWarning(
        "API key {Name} starts with \"{Prefix}\" but isn't followed by 64 hex digits, so it will never match.",
        key.Name, ApiKeyAuthenticationHandler.HashPrefix);
}
if (!app.Environment.IsDevelopment())
{
    foreach (var key in apiKeys.Where(k => k.IsValid && !k.IsHashed && !k.IsDevelopmentKey))
    {
        app.Logger.LogInformation(
            "API key {Name} is stored as the key itself. Consider storing its SHA-256 hash instead (\"{Prefix}...\", see the README).",
            key.Name, ApiKeyAuthenticationHandler.HashPrefix);
    }
}

if (!string.IsNullOrWhiteSpace(app.Configuration[Deprecation.SunsetSetting]) && Deprecation.Sunset(app.Configuration) is null)
{
    app.Logger.LogWarning("{Setting} is \"{Value}\", which isn't a date (use yyyy-MM-dd), so no Sunset header is sent.",
        Deprecation.SunsetSetting, app.Configuration[Deprecation.SunsetSetting]);
}

app.MapControllers();
app.MapHealthChecks("/health");

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();                                                     // /openapi/v1.json
    app.MapScalarApiReference(options => options                          // /scalar
        .WithTitle("Demo API")
        .AddPreferredSecuritySchemes(ApiKeyAuthenticationHandler.SchemeName)); // asks for the key on the page
}

app.Run();

// Lets the test project start the app with WebApplicationFactory<Program>.
public partial class Program { }
