using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // log4net's configuration is shared by the whole test process, so these tests
    // must not run at the same time as other tests.
    [CollectionDefinition(nameof(SqlServerCollection), DisableParallelization = true)]
    public class SqlServerCollection { }

    // End-to-end tests against a real SQL Server: the database script, the API's queries,
    // and log4net's writes to the Log table. Set DEMO_TEST_SQL_SERVER to run them.
    [Collection(nameof(SqlServerCollection))]
    public class SqlServerTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        public SqlServerTests()
        {
            if (SqlServerDatabase.IsConfigured)
            {
                SqlServerDatabase.Recreate();
            }
        }

        private static void RequireSqlServer() =>
            Assert.SkipUnless(SqlServerDatabase.IsConfigured,
                $"Set {SqlServerDatabase.EnvironmentVariable} to run the SQL Server tests.");

        // Runs the app in SQL Server mode. The connection strings come from configuration,
        // not appsettings.json (which points at localhost\SQLEXPRESS), so Log rows only
        // appear if log4net uses the app's settings too.
        private static WebApplicationFactory<Program> CreateFactory(string apiDatabase = "Demo") =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Database:Provider"] = "SqlServer",
                    ["ConnectionStrings:DemoConnection"] = SqlServerDatabase.ConnectionString(apiDatabase),
                    ["ConnectionStrings:log4net"] = SqlServerDatabase.ConnectionString("Demo"),
                }));
            });

        private static async Task<T> WaitForAsync<T>(Func<T> read, Func<T, bool> done)
        {
            var value = read();
            for (var i = 0; i < 50 && !done(value); i++)
            {
                await Task.Delay(100, Ct);
                value = read();
            }
            return value;
        }

        [Fact]
        public void Script_CreatesTablesAndSampleRows()
        {
            RequireSqlServer();

            Assert.Equal(3, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM ACCOUNTS"));
            Assert.Equal("Happy,Lucky,Good", SqlServerDatabase.Scalar<string>("SELECT STRING_AGG(AccountName, ',') WITHIN GROUP (ORDER BY AccountID) FROM ACCOUNTS"));
            Assert.Equal(0, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM [Log]"));
        }

        [Fact]
        public async Task Api_ReadsAndUpdatesAccounts()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClient();

            var all = await client.GetFromJsonAsync<List<Account>>("/Account/GetAllAccounts", Ct);
            Assert.Equal(new[] { "TST001", "TST002", "TST003" }, all.Select(a => a.Snam));

            Assert.Equal(2, (await client.GetFromJsonAsync<Account>("/Account/GetAccount?searchParameter=2", Ct)).AccountID);
            Assert.Equal(2, (await client.GetFromJsonAsync<Account>("/Account/GetAccount?searchParameter=lucky", Ct)).AccountID);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Account/GetAccount?searchParameter=Nobody", Ct)).StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, Ct)).StatusCode);
            Assert.Equal("Joyful", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
            Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, Ct)).StatusCode);

            // "Lucky" is a name, not a Snam: nothing may change.
            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=Lucky", null, Ct)).StatusCode);
            Assert.Equal("Lucky", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE AccountID = 2"));
        }

        [Fact]
        public async Task UpdateAccount_LengthLimitsMatchTheColumn()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClient();

            var longest = new string('a', Account.AccountNameMaxLength);
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/Account/UpdateAccount?newAccountName={longest}&snam=TST001", null, Ct)).StatusCode);
            Assert.Equal(longest, SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));

            var tooLong = new string('b', Account.AccountNameMaxLength + 1);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync($"/Account/UpdateAccount?newAccountName={tooLong}&snam=TST001", null, Ct)).StatusCode);
            Assert.Equal(longest, SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
        }

        [Fact]
        public async Task Health_ReportsWhetherTheDatabaseIsUsable()
        {
            RequireSqlServer();

            using (var factory = CreateFactory())
            {
                var healthy = await factory.CreateClient().GetAsync("/health", Ct);
                Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
            }

            using (var factory = CreateFactory(apiDatabase: "NoSuchDatabase"))
            {
                var unhealthy = await factory.CreateClient().GetAsync("/health", Ct);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unhealthy.StatusCode);
            }
        }

        [Fact]
        public async Task Logging_WritesRequestsToTheLogTable()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClient();

            await client.GetAsync("/Account/GetAllAccounts", Ct);

            var rows = await WaitForAsync(
                () => SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM [Log] WHERE [Level] = 'INFO' AND [Message] LIKE 'Get All Accounts Action %'"),
                count => count >= 2);
            Assert.Equal(2, rows);
            Assert.Equal(0, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM [Log] WHERE [Exception] IS NOT NULL"));
        }

        [Fact]
        public async Task Logging_StoresExceptionDetailsForErrors()
        {
            RequireSqlServer();
            // The API points at a database that doesn't exist; log4net still logs to Demo.
            using var factory = CreateFactory(apiDatabase: "NoSuchDatabase");
            var client = factory.CreateClient();

            var response = await client.GetAsync("/Account/GetAllAccounts", Ct);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

            var exception = await WaitForAsync(
                () => SqlServerDatabase.Scalar<string>("SELECT TOP 1 [Exception] FROM [Log] WHERE [Level] = 'ERROR' ORDER BY Id DESC"),
                value => value is not null);
            Assert.NotNull(exception);
            Assert.Contains("SqlException", exception);
            Assert.Contains("NoSuchDatabase", exception);
        }
    }
}
