using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Demo
{
    // Reports whether the accounts database can be used: for SQL Server, it connects and reads
    // the ACCOUNTS and AccountChanges tables (so a missing database or table also shows as unhealthy).
    public class DatabaseHealthCheck : IHealthCheck
    {
        private readonly IConfiguration _configuration;
        private readonly DatabaseHealthCache _cache;

        public DatabaseHealthCheck(IConfiguration configuration, DatabaseHealthCache cache)
        {
            _configuration = configuration;
            _cache = cache;
        }

        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            if (DatabaseProvider.IsInMemory(_configuration["Database:Provider"]))
            {
                return Task.FromResult(HealthCheckResult.Healthy("In-memory database."));
            }

            // A few seconds' old result is fine for /health, and keeps a flood of requests off the database.
            var seconds = Math.Max(0, _configuration.GetValue<int?>(DatabaseHealthCache.CacheSecondsSetting) ?? DatabaseHealthCache.DefaultCacheSeconds);
            return _cache.GetAsync(CheckSqlServerAsync, TimeSpan.FromSeconds(seconds), cancellationToken);
        }

        private async Task<HealthCheckResult> CheckSqlServerAsync(CancellationToken cancellationToken)
        {
            try
            {
                await using var connection = new SqlConnection(_configuration.GetConnectionString("DemoConnection"));
                await connection.OpenAsync(cancellationToken);
                await using (var accounts = new SqlCommand("SELECT TOP (1) 1 FROM [dbo].[ACCOUNTS]", connection))
                {
                    await accounts.ExecuteScalarAsync(cancellationToken);
                }
                try
                {
                    // Changes to accounts fail without the audit trail table.
                    await using var changes = new SqlCommand("SELECT TOP (0) 1 FROM [dbo].[AccountChanges]", connection);
                    await changes.ExecuteScalarAsync(cancellationToken);
                }
                catch (SqlException ex) when (ex.Number == 208) // invalid object name
                {
                    return HealthCheckResult.Unhealthy(
                        "The AccountChanges table is missing. Run \"Demo DB Upgrade.sql\" to add it.", ex);
                }
                return HealthCheckResult.Healthy("SQL Server is reachable.");
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or TimeoutException)
            {
                // The details go to the app's logs; the response only says the database is unavailable.
                return HealthCheckResult.Unhealthy("SQL Server is not reachable.", ex);
            }
        }
    }
}
