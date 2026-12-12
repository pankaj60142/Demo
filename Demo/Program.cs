using Demo;
using Demo.Services;
using Demo.Services.Helper;
using Demo.Services.Queries;
using Demo.Services.Repository;
using Demo.Services.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using System;
using System.Threading.Tasks;

var builder = WebApplication.CreateBuilder(args);

// Logging: console and debug output, plus the Windows Event Log on Windows.
// log4net (file and Log table) is set up separately below.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();
if (OperatingSystem.IsWindows())
{
    builder.Logging.AddEventLog();
}

// Database: "SqlServer" (default) or "InMemory", from Database:Provider in appsettings.json
// or the Database__Provider environment variable. The setting is read from the app's final
// configuration (when the repository is first needed), so test overrides apply too.
builder.Services.AddTransient<IDataContext, DataContext>();
builder.Services.AddSingleton<InMemoryAccountRepository>(); // one shared instance, so changes last while the app runs
builder.Services.AddTransient<IAccountRepository>(services =>
    DatabaseProvider.IsInMemory(services.GetRequiredService<IConfiguration>()["Database:Provider"])
        ? services.GetRequiredService<InMemoryAccountRepository>()
        : ActivatorUtilities.CreateInstance<AccountRepository>(services));
builder.Services.AddTransient<IHelper, Helper>();
builder.Services.AddTransient<IAccountService, AccountService>();
builder.Services.AddControllers();

// Writes batched log4net entries to the Log table every few seconds and at shutdown.
builder.Services.AddHostedService<Log4NetFlushService>();

// GET /health: "Healthy" (200) or "Unhealthy" (503), including a database check.
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", timeout: TimeSpan.FromSeconds(10));

// Built-in OpenAPI document generation (served at /openapi/v1.json in Development).
builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info = new OpenApiInfo { Title = "Demo", Version = "v1" };
        return Task.CompletedTask;
    });
});

var app = builder.Build();

// Checked here so an unknown Database:Provider stops the app at startup, not on the first request.
var useInMemoryDatabase = DatabaseProvider.IsInMemory(app.Configuration["Database:Provider"]);
Log4NetSetup.Configure(app.Environment, app.Configuration, useInMemoryDatabase);

// In Development, WebApplication shows the developer exception page automatically.
app.UseHttpsRedirection();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();                                                     // /openapi/v1.json
    app.MapScalarApiReference(options => options.WithTitle("Demo API")); // /scalar
}

app.Run();

// Lets the test project start the app with WebApplicationFactory<Program>.
public partial class Program { }
