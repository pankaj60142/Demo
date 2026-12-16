using Demo.Services;
using Demo.Services.Repository;
using Demo.Services.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    // ETags on account responses, If-None-Match on reads, and If-Match on changes.
    public class ETagTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly FakeAccountRepository _repository = new();
        private readonly HttpClient _client;

        public ETagTests()
        {
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseTestApiKey();
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAccountRepository>();
                    services.AddSingleton<IAccountRepository>(_repository);
                });
            });
            _client = factory.CreateClientWithApiKey();
        }

        private async Task<string> ETagOf(string snam)
        {
            var response = await _client.GetAsync($"/accounts/by-snam/{snam}", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return response.Headers.ETag.ToString();
        }

        private Task<HttpResponseMessage> Send(HttpMethod method, string url, string ifMatch = null, string ifNoneMatch = null, object body = null)
        {
            var request = new HttpRequestMessage(method, url);
            if (body is not null) request.Content = JsonContent.Create(body);
            if (ifMatch is not null) request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
            if (ifNoneMatch is not null) request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
            return _client.SendAsync(request, Ct);
        }

        private Task<HttpResponseMessage> Rename(string snam, string name, string ifMatch) =>
            Send(HttpMethod.Patch, $"/accounts/by-snam/{snam}", ifMatch, body: new { accountName = name });

        // ---- ETag header ----

        [Fact]
        public async Task SingleAccountResponses_HaveAStrongETag()
        {
            var bySnam = await _client.GetAsync("/accounts/by-snam/TST001", Ct);
            var byId = await _client.GetAsync("/accounts/1", Ct);
            var search = await _client.GetAsync("/accounts/search?term=Happy", Ct);

            Assert.False(bySnam.Headers.ETag.IsWeak);
            Assert.Matches("^\"[0-9a-f]{32}\"$", bySnam.Headers.ETag.Tag);
            Assert.Equal(bySnam.Headers.ETag, byId.Headers.ETag);
            Assert.Equal(bySnam.Headers.ETag, search.Headers.ETag);
            Assert.NotEqual(bySnam.Headers.ETag, (await _client.GetAsync("/accounts/2", Ct)).Headers.ETag);
        }

        [Fact]
        public async Task ETag_ChangesWithTheName_AndComesBackWithIt()
        {
            var before = await ETagOf("TST001");

            var renamed = await Rename("TST001", "Joyful", ifMatch: null);
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
            var after = renamed.Headers.ETag.ToString();

            Assert.NotEqual(before, after);
            Assert.Equal(after, await ETagOf("TST001"));
            await Rename("TST001", "Happy", ifMatch: null);
            Assert.Equal(before, await ETagOf("TST001"));
        }

        [Fact]
        public async Task Create_ReturnsTheNewAccountsETag()
        {
            var created = await _client.PostAsJsonAsync("/accounts", new { accountName = "New", snam = "TST900" }, Ct);

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Equal(created.Headers.ETag.ToString(), await ETagOf("TST900"));
        }

        // ---- If-None-Match ----

        [Fact]
        public async Task IfNoneMatch_Unchanged_Gives304WithoutABody()
        {
            var etag = await ETagOf("TST001");

            foreach (var url in new[] { "/accounts/by-snam/TST001", "/accounts/1" })
            {
                foreach (var header in new[] { etag, "W/" + etag, "\"other\", " + etag, "*" })
                {
                    var response = await Send(HttpMethod.Get, url, ifNoneMatch: header);

                    Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
                    Assert.Equal(etag, response.Headers.ETag.ToString());
                    Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
                }
            }
        }

        [Fact]
        public async Task IfNoneMatch_Changed_GivesTheAccount()
        {
            var etag = await ETagOf("TST001");
            await Rename("TST001", "Joyful", ifMatch: null);

            var response = await Send(HttpMethod.Get, "/accounts/by-snam/TST001", ifNoneMatch: etag);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Joyful", (await response.Content.ReadFromJsonAsync<Account>(Ct)).AccountName);
        }

        [Fact]
        public async Task IfNoneMatch_UnknownAccount_Is404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/accounts/by-snam/NOPE", ifNoneMatch: "*")).StatusCode);
        }

        // ---- If-Match on PATCH ----

        [Fact]
        public async Task IfMatch_Current_Renames()
        {
            var etag = await ETagOf("TST001");

            var response = await Rename("TST001", "Joyful", etag);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Joyful", _repository.Accounts[0].AccountName);
            Assert.NotEqual(etag, response.Headers.ETag.ToString());
        }

        [Fact]
        public async Task IfMatch_Stale_Gives412AndChangesNothing()
        {
            var stale = await ETagOf("TST001");
            await Rename("TST001", "Changed by someone else", ifMatch: null);
            var current = await ETagOf("TST001");

            var response = await Rename("TST001", "Joyful", stale);

            Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(current, response.Headers.ETag.ToString()); // so the client can retry
            Assert.Equal("Changed by someone else", _repository.Accounts[0].AccountName);
            Assert.Single(_repository.Changes);
        }

        [Theory]
        [InlineData("*")]
        [InlineData("\"stale\", {0}")]
        public async Task IfMatch_StarOrAListContainingTheETag_Renames(string format)
        {
            var header = string.Format(format, await ETagOf("TST001"));

            Assert.Equal(HttpStatusCode.OK, (await Rename("TST001", "Joyful", header)).StatusCode);
        }

        [Fact]
        public async Task IfMatch_WeakETag_NeverMatches()
        {
            var response = await Rename("TST001", "Joyful", "W/" + await ETagOf("TST001"));

            Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
            Assert.Equal("Happy", _repository.Accounts[0].AccountName);
        }

        [Fact]
        public async Task IfMatch_UnknownAccount_Is404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Rename("NOPE", "Joyful", "*")).StatusCode);
        }

        [Theory]
        [InlineData("not-quoted")]
        [InlineData("\"unterminated")]
        public async Task IfMatch_Malformed_Is400AndChangesNothing(string header)
        {
            var response = await Rename("TST001", "Joyful", header);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("If-Match", await response.Content.ReadAsStringAsync(Ct));
            Assert.Empty(_repository.Changes);
        }

        // ---- If-Match on DELETE ----

        [Fact]
        public async Task Delete_IfMatchCurrent_Deletes()
        {
            var response = await Send(HttpMethod.Delete, "/accounts/by-snam/TST002", await ETagOf("TST002"));

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.DoesNotContain(_repository.Accounts, a => a.Snam == "TST002");
        }

        [Fact]
        public async Task Delete_IfMatchStale_Gives412AndKeepsTheAccount()
        {
            var stale = await ETagOf("TST002");
            await Rename("TST002", "Renamed", ifMatch: null);

            var response = await Send(HttpMethod.Delete, "/accounts/by-snam/TST002", stale);

            Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
            Assert.Contains(_repository.Accounts, a => a.Snam == "TST002");
            Assert.DoesNotContain(_repository.Changes, c => c.Action == AccountChange.Deleted);
        }

        [Fact]
        public async Task Delete_IfMatchUnknownAccount_Is404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, "/accounts/by-snam/NOPE", "*")).StatusCode);
        }

        // ---- If-Match on PATCH and DELETE /accounts/{id} ----

        [Fact]
        public async Task ById_IfMatchCurrent_RenamesWithTheETagFromGetById()
        {
            var etag = (await _client.GetAsync("/accounts/1", Ct)).Headers.ETag.ToString();

            var response = await Send(HttpMethod.Patch, "/accounts/1", etag, body: new { accountName = "Joyful" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.NotEqual(etag, response.Headers.ETag.ToString());
            Assert.Equal("Joyful", _repository.Accounts[0].AccountName);
        }

        [Fact]
        public async Task ById_IfMatchStale_Gives412AndChangesNothing()
        {
            var stale = await ETagOf("TST001");
            await Rename("TST001", "Changed", ifMatch: null);
            var current = await ETagOf("TST001");

            var rename = await Send(HttpMethod.Patch, "/accounts/1", stale, body: new { accountName = "Joyful" });
            var delete = await Send(HttpMethod.Delete, "/accounts/1", stale);

            Assert.Equal(HttpStatusCode.PreconditionFailed, rename.StatusCode);
            Assert.Equal(current, rename.Headers.ETag.ToString());
            Assert.Equal(HttpStatusCode.PreconditionFailed, delete.StatusCode);
            Assert.Equal(current, delete.Headers.ETag.ToString());
            Assert.Equal("Changed", _repository.Accounts[0].AccountName);
            Assert.Single(_repository.Changes);
        }

        [Fact]
        public async Task ById_DeleteIfMatchCurrent_Deletes()
        {
            var response = await Send(HttpMethod.Delete, "/accounts/2", await ETagOf("TST002"));

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.DoesNotContain(_repository.Accounts, a => a.AccountID == 2);
        }

        [Theory]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task ById_IfMatchMalformed_Is400AndChangesNothing(string method)
        {
            var response = await Send(new HttpMethod(method), "/accounts/1", "not-an-etag",
                body: method == "PATCH" ? new { accountName = "Joyful" } : null);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
            Assert.Empty(_repository.Changes);
        }

        [Theory]
        [InlineData("PATCH")]
        [InlineData("DELETE")]
        public async Task ById_IfMatchUnknownAccount_Is404(string method)
        {
            var response = await Send(new HttpMethod(method), "/accounts/99", "*",
                body: method == "PATCH" ? new { accountName = "Joyful" } : null);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // ---- A change between the check and the save ----

        [Fact]
        public async Task Service_ChangeBetweenCheckAndSave_IsNotOverwritten()
        {
            var fake = new FakeAccountRepository();
            var racing = new RenamedAfterReadRepository(fake, "Changed in between");
            var service = new AccountService(racing);
            var etag = AccountETag.For(new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" });

            var result = await service.UpdateAccountName("TST001", "Joyful", "tester",
                account => AccountETag.MatchesAny(new[] { etag }, account));

            Assert.Equal(UpdateOutcome.PreconditionFailed, result.Outcome);
            Assert.Equal("Changed in between", fake.Accounts[0].AccountName);
            Assert.Empty(fake.Changes);
        }

        [Fact]
        public async Task Service_DeleteAfterAChangeInBetween_IsRefused()
        {
            var fake = new FakeAccountRepository();
            var service = new AccountService(new RenamedAfterReadRepository(fake, "Changed in between"));
            var etag = AccountETag.For(new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" });

            var result = await service.DeleteAccountBySnam("TST001", "tester", account => AccountETag.MatchesAny(new[] { etag }, account));

            Assert.Equal(DeleteOutcome.PreconditionFailed, result.Outcome);
            Assert.Equal(3, fake.Accounts.Count);
        }

        [Fact]
        public async Task Service_ById_ChangeBetweenCheckAndSave_IsNotOverwritten()
        {
            var fake = new FakeAccountRepository();
            var service = new AccountService(new RenamedAfterReadRepository(fake, "Changed in between"));
            var etag = AccountETag.For(new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" });

            var result = await service.UpdateAccountNameById(1, "Joyful", "tester", account => AccountETag.MatchesAny(new[] { etag }, account));

            Assert.Equal(UpdateOutcome.PreconditionFailed, result.Outcome);
            Assert.Equal("Changed in between", result.Account.AccountName);
            Assert.Equal("Changed in between", fake.Accounts[0].AccountName);
            Assert.Empty(fake.Changes);
        }

        [Fact]
        public async Task Service_ById_DeleteAfterAChangeInBetween_IsRefused()
        {
            var fake = new FakeAccountRepository();
            var service = new AccountService(new RenamedAfterReadRepository(fake, "Changed in between"));
            var etag = AccountETag.For(new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" });

            var result = await service.DeleteAccountById(1, "tester", account => AccountETag.MatchesAny(new[] { etag }, account));

            Assert.Equal(DeleteOutcome.PreconditionFailed, result.Outcome);
            Assert.Equal(3, fake.Accounts.Count);
        }

        // The first read (by Snam or by ID) returns the account as it was, then someone renames it.
        private sealed class RenamedAfterReadRepository(FakeAccountRepository inner, string newName) : IAccountRepository
        {
            private bool _renamed;

            public async ValueTask<Account> GetAccountBySnam(string snam) => RenameAfterFirstRead(await inner.GetAccountBySnam(snam));

            public async ValueTask<Account> GetAccountById(int accountId) => RenameAfterFirstRead(await inner.GetAccountById(accountId));

            private Account RenameAfterFirstRead(Account account)
            {
                if (account is null || _renamed) return account;
                _renamed = true;
                var asRead = new Account { AccountID = account.AccountID, AccountName = account.AccountName, Snam = account.Snam };
                account.AccountName = newName;
                return asRead;
            }

            public Task<IEnumerable<Account>> GetAllAccounts() => inner.GetAllAccounts();
            public Task<AccountPage> FindAccounts(string search, int skip, int take) => inner.FindAccounts(search, skip, take);
            public ValueTask<Account> GetAccount(string searchInput) => inner.GetAccount(searchInput);
            public Task<int> UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy, string expectedAccountName = null) =>
                inner.UpdateAccountNameBySnam(newAccountName, snam, changedBy, expectedAccountName);
            public Task<Account> CreateAccount(string accountName, string snam, string changedBy) => inner.CreateAccount(accountName, snam, changedBy);
            public Task<int> DeleteAccountBySnam(string snam, string changedBy, string expectedAccountName = null) =>
                inner.DeleteAccountBySnam(snam, changedBy, expectedAccountName);
            public Task<int> UpdateAccountNameById(string newAccountName, int accountId, string changedBy, string expectedAccountName = null) =>
                inner.UpdateAccountNameById(newAccountName, accountId, changedBy, expectedAccountName);
            public Task<int> DeleteAccountById(int accountId, string changedBy, string expectedAccountName = null) =>
                inner.DeleteAccountById(accountId, changedBy, expectedAccountName);
            public Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit) => inner.GetAccountChanges(snam, limit);
        }
    }
}
