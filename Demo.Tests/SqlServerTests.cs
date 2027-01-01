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
        private static WebApplicationFactory<Program> CreateFactory(string apiDatabase = "Demo", double flushSeconds = 1) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseTestApiKey();
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Database:Provider"] = "SqlServer",
                    ["ConnectionStrings:DemoConnection"] = apiDatabase == "Demo"
                        ? SqlServerDatabase.ConnectionString(apiDatabase)
                        // A deliberately missing database: skip SqlClient's 10-second connection retry.
                        : SqlServerDatabase.ConnectionString(apiDatabase) + "ConnectRetryCount=0;",
                    ["ConnectionStrings:log4net"] = SqlServerDatabase.ConnectionString("Demo"),
                    ["Log4Net:FlushIntervalSeconds"] = flushSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }));
            });

        private static int LogRows(string where = "1 = 1") =>
            SqlServerDatabase.Scalar<int>($"SELECT COUNT(*) FROM [Log] WHERE {where}");

        // What the old endpoints' controller logs: a start and a finish entry for each request. The app also logs
        // a line for each request, calls to deprecated endpoints, and its own startup.
        private const string FromController = "[Logger] = 'Demo.Controllers.AccountController'";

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
            Assert.Equal(0, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));
        }

        [Fact]
        public async Task Api_ReadsAndUpdatesAccounts()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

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
        public async Task NewApi_ReadsAndUpdatesAccounts()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            var all = await client.GetFromJsonAsync<List<Account>>("/accounts", Ct);
            Assert.Equal(new[] { "TST001", "TST002", "TST003" }, all.Select(a => a.Snam));
            Assert.Equal("Lucky", (await client.GetFromJsonAsync<Account>("/accounts/2", Ct)).AccountName);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/accounts/99", Ct)).StatusCode);
            Assert.Equal(3, (await client.GetFromJsonAsync<Account>("/accounts/by-snam/tst003", Ct)).AccountID);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/accounts/by-snam/Lucky", Ct)).StatusCode);
            Assert.Equal(2, (await client.GetFromJsonAsync<Account>("/accounts/search?term=lucky", Ct)).AccountID);

            var updated = await client.PatchAsJsonAsync("/accounts/by-snam/TST001", new { accountName = "Joyful" }, Ct);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            Assert.Equal("Joyful", (await updated.Content.ReadFromJsonAsync<Account>(Ct)).AccountName);
            Assert.Equal("Joyful", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));

            // The column ignores case, so this used to match nothing and silently change nothing.
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/accounts/by-snam/TST001", new { accountName = "JOYFUL" }, Ct)).StatusCode);
            Assert.Equal("JOYFUL", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));

            var tooLong = new string('b', Account.AccountNameMaxLength + 1);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/accounts/by-snam/TST001", new { accountName = tooLong }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync("/accounts/by-snam/NOPE", new { accountName = "x" }, Ct)).StatusCode);
            Assert.Equal("JOYFUL", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
        }

        [Fact]
        public async Task NewApi_CreatesAndDeletesAccounts()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            var created = await client.PostAsJsonAsync("/accounts", new { accountName = " Brave ", snam = " TST004 " }, Ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var account = await created.Content.ReadFromJsonAsync<Account>(Ct);
            Assert.Equal((4, "Brave", "TST004"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal("/accounts/4", created.Headers.Location.AbsolutePath);
            Assert.Equal("Brave", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE AccountID = 4"));

            // Taken, including in another case.
            Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/accounts", new { accountName = "x", snam = "tst004" }, Ct)).StatusCode);
            Assert.Equal(4, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM ACCOUNTS"));

            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/accounts/by-snam/tst004", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/accounts/by-snam/TST004", Ct)).StatusCode);
            Assert.Equal("TST001,TST002,TST003", SqlServerDatabase.Scalar<string>("SELECT STRING_AGG(Snam, ',') WITHIN GROUP (ORDER BY AccountID) FROM ACCOUNTS"));
        }

        [Fact]
        public async Task NewApi_UpdatesAndDeletesById()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            var read = await client.GetAsync("/accounts/2", Ct);
            var etag = read.Headers.ETag.ToString();

            var updated = await client.PatchAsJsonAsync("/accounts/2", new { accountName = " Luckier " }, Ct);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            Assert.Equal((2, "Luckier", "TST002"), await updated.Content.ReadFromJsonAsync<Account>(Ct) is var a ? (a.AccountID, a.AccountName, a.Snam) : default);
            Assert.Equal("Happy,Luckier,Good", SqlServerDatabase.Scalar<string>("SELECT STRING_AGG(AccountName, ',') WITHIN GROUP (ORDER BY AccountID) FROM ACCOUNTS"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync("/accounts/99", new { accountName = "x" }, Ct)).StatusCode);

            // The ETag read before the rename no longer matches, for either change.
            using var staleRename = new HttpRequestMessage(HttpMethod.Patch, "/accounts/2") { Content = JsonContent.Create(new { accountName = "Stale" }) };
            staleRename.Headers.TryAddWithoutValidation("If-Match", etag);
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await client.SendAsync(staleRename, Ct)).StatusCode);
            using var staleDelete = new HttpRequestMessage(HttpMethod.Delete, "/accounts/2");
            staleDelete.Headers.TryAddWithoutValidation("If-Match", etag);
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await client.SendAsync(staleDelete, Ct)).StatusCode);

            using var delete = new HttpRequestMessage(HttpMethod.Delete, "/accounts/2");
            delete.Headers.TryAddWithoutValidation("If-Match", updated.Headers.ETag.ToString());
            Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(delete, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/accounts/2", Ct)).StatusCode);
            Assert.Equal("TST001,TST003", SqlServerDatabase.Scalar<string>("SELECT STRING_AGG(Snam, ',') WITHIN GROUP (ORDER BY AccountID) FROM ACCOUNTS"));

            // Both changes are in the audit trail, with the account's Snam.
            Assert.Equal("Deleted:TST002:Luckier:,Renamed:TST002:Lucky:Luckier", SqlServerDatabase.Scalar<string>(
                "SELECT STRING_AGG(CONCAT([Action], ':', Snam, ':', OldAccountName, ':', NewAccountName), ',') WITHIN GROUP (ORDER BY Id DESC) FROM AccountChanges WHERE AccountID = 2"));
        }

        [Fact]
        public void Script_MakesSnamUnique_IgnoringCase()
        {
            RequireSqlServer();

            var ex = Assert.Throws<Microsoft.Data.SqlClient.SqlException>(() =>
                SqlServerDatabase.Execute("Demo", "INSERT INTO ACCOUNTS (AccountName, Snam) VALUES ('Copy', 'tst001')"));

            Assert.Equal(2627, ex.Number);
            Assert.Equal(3, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM ACCOUNTS"));
        }

        [Fact]
        public async Task Repository_InsertRejectedByTheConstraint_ThrowsDuplicateSnam()
        {
            RequireSqlServer();
            // The service checks whether a Snam is taken before inserting, but two requests can
            // both pass that check. Then the constraint rejects the second insert, and the
            // repository must report it as a duplicate (which the API turns into 409, not 500).
            // Calling the repository directly skips the service's check.
            var repository = new Demo.Services.Repository.AccountRepository(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:DemoConnection"] = SqlServerDatabase.ConnectionString("Demo"),
                }).Build(),
                new Demo.Services.Queries.DataContext());

            var ex = await Assert.ThrowsAsync<Demo.Services.Repository.DuplicateSnamException>(() => repository.CreateAccount("Copy", "TST001", "tester"));

            Assert.Equal("TST001", ex.Snam);
            Assert.Equal(3, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM ACCOUNTS"));
        }

        [Fact]
        public async Task NewApi_SearchesAndPages()
        {
            RequireSqlServer();
            SqlServerDatabase.Execute("Demo", """
                INSERT INTO ACCOUNTS (AccountName, Snam) VALUES ('100% Happy', 'PCT001'), ('Under_score', 'UND001'), ('Brackets [x]', 'BRK001');
                """);
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            async Task<string[]> Snams(string query)
            {
                var accounts = await client.GetFromJsonAsync<List<Account>>("/accounts" + query, Ct);
                return accounts.Select(a => a.Snam).ToArray();
            }

            // LIKE's wildcards in a search are matched as themselves.
            Assert.Equal(new[] { "PCT001" }, await Snams("?search=%25"));
            Assert.Equal(new[] { "UND001" }, await Snams("?search=_"));
            Assert.Equal(new[] { "BRK001" }, await Snams("?search=[x]"));
            Assert.Equal(new[] { "TST001", "PCT001" }, await Snams("?search=happy"));
            Assert.Equal(new[] { "TST002" }, await Snams("?search=2"));

            // Paging in AccountID order, with the total.
            var page = await client.GetAsync("/accounts?page=2&pageSize=4", Ct);
            Assert.Equal("6", Assert.Single(page.Headers.GetValues("X-Total-Count")));
            Assert.Equal(new[] { "BRK001", "UND001" }.Order(), (await page.Content.ReadFromJsonAsync<List<Account>>(Ct)).Select(a => a.Snam).Order());
            Assert.Equal(new[] { "TST001", "TST002", "TST003", "PCT001", "UND001", "BRK001" }, await Snams(""));
        }

        [Fact]
        public async Task Repository_ExpectedName_MustMatchExactly()
        {
            RequireSqlServer();
            // If-Match: the database changes the account only if its name is still exactly the one
            // the ETag was made from. Case and trailing spaces count, though SQL Server's usual
            // comparison ignores both.
            var repository = new Demo.Services.Repository.AccountRepository(
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:DemoConnection"] = SqlServerDatabase.ConnectionString("Demo"),
                }).Build(),
                new Demo.Services.Queries.DataContext());

            Assert.Equal(0, await repository.UpdateAccountNameBySnam("Joyful", "TST001", "tester", expectedAccountName: "happy"));
            Assert.Equal(0, await repository.UpdateAccountNameBySnam("Joyful", "TST001", "tester", expectedAccountName: "Happy "));
            Assert.Equal(0, await repository.DeleteAccountBySnam("TST001", "tester", expectedAccountName: "HAPPY"));
            Assert.Equal("Happy", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
            Assert.Equal(0, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));

            Assert.Equal(1, await repository.UpdateAccountNameBySnam("Joyful", "tst001", "tester", expectedAccountName: "Happy"));
            Assert.Equal(1, await repository.DeleteAccountBySnam("TST001", "tester", expectedAccountName: "Joyful"));
            Assert.Equal(2, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));

            // The same by AccountID.
            Assert.Equal(0, await repository.UpdateAccountNameById("Luckier", 2, "tester", expectedAccountName: "lucky"));
            Assert.Equal(0, await repository.UpdateAccountNameById("Luckier", 2, "tester", expectedAccountName: "Lucky "));
            Assert.Equal(0, await repository.DeleteAccountById(2, "tester", expectedAccountName: "LUCKY"));
            Assert.Equal(1, await repository.UpdateAccountNameById("Luckier", 2, "tester", expectedAccountName: "Lucky"));
            Assert.Equal(1, await repository.DeleteAccountById(2, "tester", expectedAccountName: "Luckier"));
            Assert.Equal(0, await repository.DeleteAccountById(2, "tester"));
            Assert.Equal(4, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));
        }

        [Fact]
        public async Task NewApi_IfMatch_ProtectsAgainstLostUpdates()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            var etag = (await client.GetAsync("/accounts/by-snam/TST001", Ct)).Headers.ETag.ToString();
            using var first = new HttpRequestMessage(HttpMethod.Patch, "/accounts/by-snam/TST001") { Content = JsonContent.Create(new { accountName = "First" }) };
            first.Headers.TryAddWithoutValidation("If-Match", etag);
            using var second = new HttpRequestMessage(HttpMethod.Patch, "/accounts/by-snam/TST001") { Content = JsonContent.Create(new { accountName = "Second" }) };
            second.Headers.TryAddWithoutValidation("If-Match", etag);

            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(first, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await client.SendAsync(second, Ct)).StatusCode);
            Assert.Equal("First", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
        }

        [Fact]
        public void UpgradeScript_AddsTheConstraint_OnlyOnceDuplicatesAreFixed()
        {
            RequireSqlServer();
            // An older database: no constraint, and two accounts sharing a Snam.
            SqlServerDatabase.Execute("Demo", """
                ALTER TABLE ACCOUNTS DROP CONSTRAINT UQ_ACCOUNTS_Snam;
                INSERT INTO ACCOUNTS (AccountName, Snam) VALUES ('Copy', 'tst002');
                """);
            const string HasConstraint = "SELECT CASE WHEN OBJECT_ID(N'dbo.UQ_ACCOUNTS_Snam', N'UQ') IS NULL THEN 0 ELSE 1 END";

            var ex = Assert.Throws<Microsoft.Data.SqlClient.SqlException>(() => SqlServerDatabase.RunScript("Demo DB Upgrade.sql"));
            Assert.Contains("share a Snam", ex.Message);
            Assert.Equal(0, SqlServerDatabase.Scalar<int>(HasConstraint));
            Assert.Equal(4, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM ACCOUNTS"));

            SqlServerDatabase.Execute("Demo", "DELETE FROM ACCOUNTS WHERE AccountName = 'Copy'");
            Assert.Contains("Added the unique constraint", SqlServerDatabase.RunScript("Demo DB Upgrade.sql"));
            Assert.Equal(1, SqlServerDatabase.Scalar<int>(HasConstraint));

            // Running it again changes nothing.
            Assert.Contains("already unique", SqlServerDatabase.RunScript("Demo DB Upgrade.sql"));
        }

        [Fact]
        public async Task AuditTrail_RecordsEveryChange()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();
            var before = DateTime.UtcNow.AddSeconds(-5);

            await client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = "TST004" }, Ct);
            await client.PatchAsJsonAsync("/accounts/by-snam/tst004", new { accountName = "Braver" }, Ct);
            await client.PatchAsJsonAsync("/accounts/by-snam/TST004", new { accountName = "Braver" }, Ct); // no change: no row
            await client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, Ct);
            await client.DeleteAsync("/accounts/by-snam/TST004", Ct);

            var changes = await client.GetFromJsonAsync<List<AccountChange>>("/accounts/changes", Ct);
            Assert.Equal(new[]
            {
                (AccountChange.Deleted, 4, "TST004", "Braver", (string)null),
                (AccountChange.Renamed, 1, "TST001", "Happy", "Joyful"),
                (AccountChange.Renamed, 4, "TST004", "Brave", "Braver"),
                (AccountChange.Created, 4, "TST004", (string)null, "Brave"),
            }, changes.Select(c => (c.Action, c.AccountID, c.Snam, c.OldAccountName, c.NewAccountName)));
            Assert.All(changes, c =>
            {
                Assert.Equal(TestApiKey.ClientName, c.ChangedBy);
                Assert.InRange(c.ChangedAt, before, DateTime.UtcNow.AddSeconds(5));
            });
            Assert.Equal(4, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));

            var forOne = await client.GetFromJsonAsync<List<AccountChange>>("/accounts/changes?snam=tst001&limit=5", Ct);
            Assert.Equal("Joyful", Assert.Single(forOne).NewAccountName);

            // The time is marked as UTC in the JSON.
            var json = await client.GetStringAsync("/accounts/changes?limit=1", Ct);
            Assert.Matches("\"changedAt\":\"[0-9T:.-]+Z\"", json);
        }

        [Fact]
        public async Task AuditTrail_WithoutItsTable_NoChangeIsSaved()
        {
            RequireSqlServer();
            SqlServerDatabase.Execute("Demo", "DROP TABLE AccountChanges");
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            // Each change fails when it tries to write its audit row, and is rolled back.
            Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = "TST004" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.InternalServerError, (await client.PatchAsJsonAsync("/accounts/by-snam/TST001", new { accountName = "Joyful" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.InternalServerError, (await client.DeleteAsync("/accounts/by-snam/TST002", Ct)).StatusCode);

            Assert.Equal("Happy,Lucky,Good", SqlServerDatabase.Scalar<string>("SELECT STRING_AGG(AccountName, ',') WITHIN GROUP (ORDER BY AccountID) FROM ACCOUNTS"));

            // /health says so too.
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health", Ct)).StatusCode);
        }

        [Fact]
        public void UpgradeScript_AddsTheAuditTable()
        {
            RequireSqlServer();
            SqlServerDatabase.Execute("Demo", "DROP TABLE AccountChanges");

            Assert.Contains("Added the AccountChanges table", SqlServerDatabase.RunScript("Demo DB Upgrade.sql"));
            Assert.Equal(0, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM AccountChanges"));
            Assert.Equal(1, SqlServerDatabase.Scalar<int>("SELECT COUNT(*) FROM sys.indexes WHERE name = 'IX_AccountChanges_Snam'"));

            Assert.Contains("already exists", SqlServerDatabase.RunScript("Demo DB Upgrade.sql"));
        }

        [Fact]
        public async Task OldApi_CaseOnlyRename_IsSaved()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

            Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/Account/UpdateAccount?newAccountName=HAPPY&snam=TST001", null, Ct)).StatusCode);
            Assert.Equal("HAPPY", SqlServerDatabase.Scalar<string>("SELECT AccountName FROM ACCOUNTS WHERE Snam = 'TST001'"));
        }

        [Fact]
        public async Task UpdateAccount_LengthLimitsMatchTheColumn()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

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
                var healthy = await factory.CreateClientWithApiKey().GetAsync("/health", Ct);
                Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
            }

            using (var factory = CreateFactory(apiDatabase: "NoSuchDatabase"))
            {
                var unhealthy = await factory.CreateClientWithApiKey().GetAsync("/health", Ct);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unhealthy.StatusCode);
            }
        }

        [Fact]
        public async Task Logging_WritesRequestsToTheLogTable()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var client = factory.CreateClientWithApiKey();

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
            var client = factory.CreateClientWithApiKey();

            var response = await client.GetAsync("/Account/GetAllAccounts", Ct);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

            var exception = await WaitForAsync(
                () => SqlServerDatabase.Scalar<string>("SELECT TOP 1 [Exception] FROM [Log] WHERE [Level] = 'ERROR' ORDER BY Id DESC"),
                value => value is not null);
            Assert.NotNull(exception);
            Assert.Contains("SqlException", exception);
            Assert.Contains("NoSuchDatabase", exception);
        }

        // What the app logs through ILogger reaches the Log table too (see Log4NetLoggerProvider.cs).
        [Fact]
        public async Task Logging_WritesRequestsAndRefusedKeysToTheLogTable()
        {
            RequireSqlServer();
            using var factory = CreateFactory();
            var withKey = factory.CreateClientWithApiKey();
            var wrongKey = factory.CreateClient();
            wrongKey.DefaultRequestHeaders.Add(ApiKeyAuthenticationHandler.HeaderName, "wrong");

            await withKey.GetAsync("/accounts/1", Ct);
            await wrongKey.DeleteAsync("/accounts/1", Ct);

            Assert.Equal(1, await WaitForAsync(
                () => LogRows($"[Logger] = 'Demo.RequestLogging' AND [Level] = 'INFO' AND [Message] LIKE 'GET /accounts/1 answered 200 %key:{TestApiKey.ClientName}.'"),
                count => count >= 1));
            Assert.Equal(1, await WaitForAsync(
                () => LogRows("[Logger] = 'Demo.ApiKeyAuthenticationHandler' AND [Level] = 'WARN' AND [Message] LIKE 'Rejected a request to /accounts/1 %'"),
                count => count >= 1));
        }

        // While the database is down, /health must not write to the Log table, which may be in that database.
        [Fact]
        public async Task Logging_LeavesOutFailedHealthChecks()
        {
            RequireSqlServer();
            var factory = CreateFactory(apiDatabase: "NoSuchDatabase");

            var response = await factory.CreateClient().GetAsync("/health", Ct);
            await factory.DisposeAsync(); // writes anything waiting

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.NotEqual(0, LogRows()); // the startup entries
            Assert.Equal(0, LogRows("[Logger] LIKE '%HealthChecks%' OR [Level] = 'ERROR'"));
        }

        // Batching (see Log4Net.config): entries wait in memory until an error, a full buffer,
        // the timer (Log4Net:FlushIntervalSeconds) or shutdown writes them.

        [Fact]
        public async Task Logging_BatchesEntriesUntilShutdown()
        {
            RequireSqlServer();
            var factory = CreateFactory(flushSeconds: 3600); // no timer flush during the test
            var client = factory.CreateClientWithApiKey();
            // Entries the previous test's app logged while it stopped are written when this app sets up log4net.
            var before = LogRows();

            for (var i = 0; i < 3; i++)
            {
                await client.GetAsync("/Account/GetAllAccounts", Ct);
            }
            await Task.Delay(500, Ct);
            Assert.Equal(before, LogRows()); // all waiting in the buffer

            await factory.DisposeAsync(); // stopping the app flushes them
            Assert.Equal(6, LogRows(FromController + " AND [Level] = 'INFO'"));
        }

        [Fact]
        public async Task Logging_TimerWritesWaitingEntries()
        {
            RequireSqlServer();
            using var factory = CreateFactory(flushSeconds: 1);
            var client = factory.CreateClientWithApiKey();

            await client.GetAsync("/Account/GetAllAccounts", Ct);

            var rows = await WaitForAsync(() => LogRows(FromController), count => count >= 2);
            Assert.Equal(2, rows); // written by the timer, while the app keeps running
        }

        [Fact]
        public async Task Logging_ErrorWritesImmediatelyWithEntriesBeforeIt()
        {
            RequireSqlServer();
            using var factory = CreateFactory(apiDatabase: "NoSuchDatabase", flushSeconds: 3600);
            var client = factory.CreateClientWithApiKey();

            Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync("/Account/GetAllAccounts", Ct)).StatusCode);

            // No timer and no shutdown: the ERROR entry triggers the write, and the INFO entry
            // logged before it goes in the same batch.
            Assert.Equal(1, LogRows("[Level] = 'ERROR'"));
            Assert.Equal(1, LogRows("[Level] = 'INFO' AND [Message] = 'Get All Accounts Action start'"));
        }

        [Fact]
        public async Task Logging_FullBufferIsWrittenWithoutWaiting()
        {
            RequireSqlServer();
            using var factory = CreateFactory(flushSeconds: 3600);
            var client = factory.CreateClientWithApiKey();
            // Entries the previous test's app logged while it stopped are written when this app sets up log4net.
            var before = LogRows();

            // Each request logs 4 entries, and the app a few at startup, so 13 requests log between 51 and 100.
            // The buffer holds 50, so the 51st entry sends a batch and the rest wait.
            for (var i = 0; i < 13; i++)
            {
                await client.GetAsync("/Account/GetAllAccounts", Ct);
            }

            Assert.InRange(LogRows() - before, 50, 51);
        }
    }
}
