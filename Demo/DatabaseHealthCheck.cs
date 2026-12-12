using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Demo
{
    // Reports whether the accounts database can be used: for SQL Server, it connects and reads
    // the ACCOUNTS table (so a missing database or table also shows as unhealthy).
    public class DatabaseHealthCheck : IHealthCheck
    {
        private readonly IConfiguration _configuration;

        public DatabaseHealthCheck(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            if (DatabaseProvider.IsInMemory(_configuration["Database:Provider"]))
            {
                return HealthCheckResult.Healthy("In-memory database.");
            }

            try
            {
                await using var connection = new SqlConnection(_configuration.GetConnectionString("DemoConnection"));
                await connection.OpenAsync(cancellationToken);
                await using var command = new SqlCommand("SELECT TOP (1) 1 FROM [dbo].[ACCOUNTS]", connection);
                await command.ExecuteScalarAsync(cancellationToken);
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
