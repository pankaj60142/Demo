using Demo.Services.Repository;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // Tests for the new /accounts endpoints (AccountsController).
    public class AccountsApiTests
    {
        private readonly FakeAccountRepository _repository = new();
        private readonly HttpClient _client;
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        public AccountsApiTests()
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

        private Task<HttpResponseMessage> PatchName(string snam, object body) =>
            _client.PatchAsJsonAsync($"/accounts/by-snam/{snam}", body, Ct);

        private static async Task<Dictionary<string, string[]>> Errors(HttpResponseMessage response)
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            return doc.RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>();
        }

        // ---- GET /accounts ----

        [Fact]
        public async Task List_ReturnsEveryAccount()
        {
            var accounts = await _client.GetFromJsonAsync<List<Account>>("/accounts", Ct);

            Assert.Equal(new[] { "TST001", "TST002", "TST003" }, accounts.Select(a => a.Snam));
        }

        // ---- GET /accounts/{id} ----

        [Fact]
        public async Task GetById_ReturnsThatAccount()
        {
            var account = await _client.GetFromJsonAsync<Account>("/accounts/2", Ct);

            Assert.Equal("Lucky", account.AccountName);
        }

        [Fact]
        public async Task GetById_Unknown_Returns404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/99", Ct)).StatusCode);
        }

        [Fact]
        public async Task GetById_NotANumber_Returns404()
        {
            // "{id:int}" only matches numbers, so /accounts/abc is no route at all.
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/abc", Ct)).StatusCode);
        }

        // ---- GET /accounts/by-snam/{snam} ----

        [Theory]
        [InlineData("TST003")]
        [InlineData("tst003")]
        public async Task GetBySnam_ReturnsThatAccount_IgnoringCase(string snam)
        {
            var account = await _client.GetFromJsonAsync<Account>($"/accounts/by-snam/{snam}", Ct);

            Assert.Equal(3, account.AccountID);
        }

        [Fact]
        public async Task GetBySnam_MatchesOnlySnam()
        {
            // "Lucky" is a name, not a Snam.
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/by-snam/Lucky", Ct)).StatusCode);
        }

        [Fact]
        public async Task GetBySnam_TooLong_Returns400()
        {
            var response = await _client.GetAsync($"/accounts/by-snam/{new string('S', 51)}", Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("snam must be 50 characters or fewer.", (await Errors(response))["snam"].Single());
        }

        // ---- GET /accounts/search?term= ----

        [Theory]
        [InlineData("2")]
        [InlineData("lucky")]
        [InlineData("TST002")]
        [InlineData("%20TST002%20")]
        public async Task Search_MatchesIdNameOrSnam(string term)
        {
            var account = await _client.GetFromJsonAsync<Account>($"/accounts/search?term={term}", Ct);

            Assert.Equal(2, account.AccountID);
        }

        [Fact]
        public async Task Search_NoMatch_Returns404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/search?term=Nobody", Ct)).StatusCode);
        }

        [Theory]
        [InlineData("/accounts/search")]
        [InlineData("/accounts/search?term=%20%20")]
        public async Task Search_MissingTerm_Returns400WithError(string url)
        {
            var response = await _client.GetAsync(url, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("term is required.", (await Errors(response))["term"].Single());
        }

        // ---- PATCH /accounts/by-snam/{snam} ----

        [Fact]
        public async Task UpdateName_ChangesOnlyTheNameAndReturnsTheAccount()
        {
            var response = await PatchName("TST001", new { accountName = "  Joyful  " });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var account = await response.Content.ReadFromJsonAsync<Account>(Ct);
            Assert.Equal((1, "Joyful", "TST001"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal("Joyful", _repository.Accounts.Single(a => a.AccountID == 1).AccountName);
            Assert.Equal("Lucky", _repository.Accounts.Single(a => a.AccountID == 2).AccountName);
        }

        [Fact]
        public async Task UpdateName_SameName_Returns200WithoutWriting()
        {
            var response = await PatchName("TST001", new { accountName = "Happy" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Happy", (await response.Content.ReadFromJsonAsync<Account>(Ct)).AccountName);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateName_CaseOnlyChange_IsSaved()
        {
            var response = await PatchName("tst001", new { accountName = "HAPPY" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("HAPPY", _repository.Accounts.Single(a => a.AccountID == 1).AccountName);
        }

        [Fact]
        public async Task UpdateName_UnknownSnam_Returns404()
        {
            var response = await PatchName("NOPE", new { accountName = "Joyful" });

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateName_NameAtMaxLength_IsAccepted()
        {
            var name = new string('a', Account.AccountNameMaxLength);

            Assert.Equal(HttpStatusCode.OK, (await PatchName("TST001", new { accountName = name })).StatusCode);
            Assert.Equal(name, _repository.Accounts.Single(a => a.AccountID == 1).AccountName);
        }

        [Theory]
        [InlineData(null, "accountName is required.")]
        [InlineData("   ", "accountName is required.")]
        [InlineData("TOO_LONG", "accountName must be 240 characters or fewer.")]
        public async Task UpdateName_InvalidName_Returns400WithError(string name, string error)
        {
            if (name == "TOO_LONG")
            {
                name = new string('a', Account.AccountNameMaxLength + 1);
            }

            var response = await PatchName("TST001", new { accountName = name });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(error, (await Errors(response))["accountName"].Single());
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateName_InvalidNameAndSnam_ReportsBoth()
        {
            var response = await PatchName(new string('S', 51), new { accountName = "" });

            var errors = await Errors(response);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(new[] { "accountName", "snam" }, errors.Keys.OrderBy(k => k));
        }

        [Fact]
        public async Task UpdateName_NoBody_Returns400()
        {
            var content = new StringContent("", Encoding.UTF8, "application/json");

            var response = await _client.PatchAsync("/accounts/by-snam/TST001", content, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateName_NotJson_Returns415()
        {
            var content = new StringContent("accountName=Joyful", Encoding.UTF8, "application/x-www-form-urlencoded");

            var response = await _client.PatchAsync("/accounts/by-snam/TST001", content, Ct);

            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        }

        // ---- POST /accounts ----

        [Fact]
        public async Task Create_Returns201WithTheAccountAndItsUrl()
        {
            var response = await _client.PostAsJsonAsync("/accounts", new { accountName = "  Brave ", snam = " TST004 " }, Ct);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var account = await response.Content.ReadFromJsonAsync<Account>(Ct);
            Assert.Equal((4, "Brave", "TST004"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal("/accounts/4", response.Headers.Location.AbsolutePath);

            var fetched = await _client.GetFromJsonAsync<Account>(response.Headers.Location, Ct);
            Assert.Equal("Brave", fetched.AccountName);
        }

        [Theory]
        [InlineData("TST001")]
        [InlineData("tst001")]
        public async Task Create_SnamTaken_Returns409(string snam)
        {
            var response = await _client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam }, Ct);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("Snam already in use.", doc.RootElement.GetProperty("title").GetString());
            Assert.Equal($"An account with Snam '{snam}' already exists.", doc.RootElement.GetProperty("detail").GetString());
            Assert.Equal(3, _repository.Accounts.Count);
        }

        [Fact]
        public async Task Create_InvalidValues_Returns400ForEach()
        {
            var response = await _client.PostAsJsonAsync("/accounts",
                new { accountName = new string('a', Account.AccountNameMaxLength + 1), snam = " " }, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var errors = await Errors(response);
            Assert.Equal("accountName must be 240 characters or fewer.", errors["accountName"].Single());
            Assert.Equal("snam is required.", errors["snam"].Single());
            Assert.Equal(3, _repository.Accounts.Count);
        }

        [Fact]
        public async Task Create_SnamTooLong_Returns400()
        {
            var response = await _client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = new string('S', 51) }, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("snam must be 50 characters or fewer.", (await Errors(response))["snam"].Single());
        }

        [Fact]
        public async Task Create_NoBody_Returns400()
        {
            var response = await _client.PostAsync("/accounts", new StringContent("", Encoding.UTF8, "application/json"), Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
        }

        // ---- DELETE /accounts/by-snam/{snam} ----

        [Fact]
        public async Task Delete_Returns204AndRemovesOnlyThatAccount()
        {
            var response = await _client.DeleteAsync("/accounts/by-snam/tst002", Ct);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(new[] { "TST001", "TST003" }, _repository.Accounts.Select(a => a.Snam));
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/2", Ct)).StatusCode);
        }

        [Fact]
        public async Task Delete_UnknownSnam_Returns404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/accounts/by-snam/NOPE", Ct)).StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
        }

        [Fact]
        public async Task Delete_MatchesOnlySnam()
        {
            // "Lucky" is a name and "2" an ID, not Snams.
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/accounts/by-snam/Lucky", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/accounts/by-snam/2", Ct)).StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
        }

        [Fact]
        public async Task Delete_SnamTooLong_Returns400()
        {
            var response = await _client.DeleteAsync($"/accounts/by-snam/{new string('S', 51)}", Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task CreateAfterDelete_CanReuseTheSnam()
        {
            await _client.DeleteAsync("/accounts/by-snam/TST003", Ct);

            var response = await _client.PostAsJsonAsync("/accounts", new { accountName = "Better", snam = "TST003" }, Ct);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        // ---- PATCH /accounts/{id} ----

        [Fact]
        public async Task UpdateNameById_ChangesOnlyTheNameAndReturnsTheAccount()
        {
            var response = await _client.PatchAsJsonAsync("/accounts/2", new { accountName = "  Luckier  " }, Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.NotNull(response.Headers.ETag);
            var account = await response.Content.ReadFromJsonAsync<Account>(Ct);
            Assert.Equal((2, "Luckier", "TST002"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal(new[] { "Happy", "Luckier", "Good" }, _repository.Accounts.Select(a => a.AccountName));
        }

        [Fact]
        public async Task UpdateNameById_SameName_Returns200WithoutWriting()
        {
            var response = await _client.PatchAsJsonAsync("/accounts/1", new { accountName = "Happy" }, Ct);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
            Assert.Empty(_repository.Changes);
        }

        [Theory]
        [InlineData("/accounts/99")]
        [InlineData("/accounts/0")]
        [InlineData("/accounts/-1")]
        public async Task UpdateNameById_Unknown_Returns404(string url)
        {
            var response = await _client.PatchAsJsonAsync(url, new { accountName = "Joyful" }, Ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Empty(_repository.Changes);
        }

        [Fact]
        public async Task UpdateNameById_NotANumber_Returns404()
        {
            // "/accounts/TST001" is no route: Snams go to /accounts/by-snam/{snam}.
            var response = await _client.PatchAsJsonAsync("/accounts/TST001", new { accountName = "Joyful" }, Ct);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("Happy", _repository.Accounts[0].AccountName);
        }

        [Theory]
        [InlineData("", "accountName is required.")]
        [InlineData("   ", "accountName is required.")]
        [InlineData(null, "accountName is required.")]
        public async Task UpdateNameById_InvalidName_Returns400WithError(string name, string error)
        {
            var response = await _client.PatchAsJsonAsync("/accounts/1", new { accountName = name }, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(error, (await Errors(response))["accountName"].Single());
            Assert.Equal("Happy", _repository.Accounts[0].AccountName);
        }

        [Fact]
        public async Task UpdateNameById_NameTooLong_Returns400()
        {
            var response = await _client.PatchAsJsonAsync("/accounts/1", new { accountName = new string('x', Account.AccountNameMaxLength + 1) }, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await Errors(response)).ContainsKey("accountName"));
        }

        // ---- DELETE /accounts/{id} ----

        [Fact]
        public async Task DeleteById_Returns204AndRemovesOnlyThatAccount()
        {
            var response = await _client.DeleteAsync("/accounts/2", Ct);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(new[] { "TST001", "TST003" }, _repository.Accounts.Select(a => a.Snam));
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/accounts/by-snam/TST002", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/accounts/2", Ct)).StatusCode);
        }

        [Theory]
        [InlineData("/accounts/99")]
        [InlineData("/accounts/0")]
        public async Task DeleteById_Unknown_Returns404(string url)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync(url, Ct)).StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
        }

        [Fact]
        public async Task DeleteById_NotANumber_Returns404()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync("/accounts/TST001", Ct)).StatusCode);
            Assert.Equal(3, _repository.Accounts.Count);
        }

        // ---- Audit trail ----

        [Fact]
        public async Task Changes_ById_AreRecordedWithTheKeyName()
        {
            var created = await (await _client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = "TST004" }, Ct))
                .Content.ReadFromJsonAsync<Account>(Ct);
            await _client.PatchAsJsonAsync($"/accounts/{created.AccountID}", new { accountName = "Braver" }, Ct);
            await _client.DeleteAsync($"/accounts/{created.AccountID}", Ct);

            Assert.Equal(new[]
            {
                (AccountChange.Created, 4, "TST004", (string)null, "Brave"),
                (AccountChange.Renamed, 4, "TST004", "Brave", "Braver"),
                (AccountChange.Deleted, 4, "TST004", "Braver", (string)null),
            }, _repository.Changes.Select(c => (c.Action, c.AccountID, c.Snam, c.OldAccountName, c.NewAccountName)));
            Assert.All(_repository.Changes, c => Assert.Equal(TestApiKey.ClientName, c.ChangedBy));
        }

        [Fact]
        public async Task Changes_AreRecordedWithTheKeyName()
        {
            await _client.PostAsJsonAsync("/accounts", new { accountName = "Brave", snam = "TST004" }, Ct);
            await PatchName("TST004", new { accountName = "Braver" });
            await _client.DeleteAsync("/accounts/by-snam/TST004", Ct);

            Assert.Equal(new[]
            {
                (AccountChange.Created, 4, "TST004", (string)null, "Brave"),
                (AccountChange.Renamed, 4, "TST004", "Brave", "Braver"),
                (AccountChange.Deleted, 4, "TST004", "Braver", (string)null),
            }, _repository.Changes.Select(c => (c.Action, c.AccountID, c.Snam, c.OldAccountName, c.NewAccountName)));
            Assert.All(_repository.Changes, c => Assert.Equal(TestApiKey.ClientName, c.ChangedBy));
        }

        [Fact]
        public async Task Changes_NothingRecordedWhenNothingChanges()
        {
            await PatchName("TST001", new { accountName = "Happy" });                                     // same name
            await PatchName("NOPE", new { accountName = "Joyful" });                                      // unknown Snam
            await _client.DeleteAsync("/accounts/by-snam/NOPE", Ct);                                       // unknown Snam
            await _client.PostAsJsonAsync("/accounts", new { accountName = "Copy", snam = "tst001" }, Ct); // Snam taken

            Assert.Empty(_repository.Changes);
        }

        [Fact]
        public async Task Changes_OldUpdateEndpointIsRecordedToo()
        {
            await _client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, Ct);

            var change = Assert.Single(_repository.Changes);
            Assert.Equal((AccountChange.Renamed, "Happy", "Joyful", TestApiKey.ClientName),
                (change.Action, change.OldAccountName, change.NewAccountName, change.ChangedBy));
        }

        [Fact]
        public async Task GetChanges_ReturnsNewestFirst_FilteredAndLimited()
        {
            await PatchName("TST001", new { accountName = "One" });
            await PatchName("TST002", new { accountName = "Two" });
            await PatchName("TST001", new { accountName = "Three" });

            var all = await _client.GetFromJsonAsync<List<AccountChange>>("/accounts/changes", Ct);
            Assert.Equal(new[] { "Three", "Two", "One" }, all.Select(c => c.NewAccountName));

            var forOne = await _client.GetFromJsonAsync<List<AccountChange>>("/accounts/changes?snam=tst001", Ct);
            Assert.Equal(new[] { "Three", "One" }, forOne.Select(c => c.NewAccountName));

            var latest = await _client.GetFromJsonAsync<List<AccountChange>>("/accounts/changes?limit=1", Ct);
            Assert.Equal("Three", Assert.Single(latest).NewAccountName);
        }

        [Theory]
        [InlineData("/accounts/changes?limit=0", "limit", "limit must be between 1 and 500.")]
        [InlineData("/accounts/changes?limit=501", "limit", "limit must be between 1 and 500.")]
        [InlineData("/accounts/changes?snam=SSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSSS", "snam", "snam must be 50 characters or fewer.")]
        public async Task GetChanges_InvalidQuery_Returns400(string url, string field, string error)
        {
            var response = await _client.GetAsync(url, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(error, (await Errors(response))[field].Single());
        }

        // ---- Errors ----

        [Theory]
        [InlineData("GET", "/accounts")]
        [InlineData("GET", "/accounts/1")]
        [InlineData("GET", "/accounts/by-snam/TST001")]
        [InlineData("GET", "/accounts/search?term=1")]
        [InlineData("PATCH", "/accounts/by-snam/TST001")]
        [InlineData("POST", "/accounts")]
        [InlineData("DELETE", "/accounts/by-snam/TST001")]
        [InlineData("PATCH", "/accounts/1")]
        [InlineData("DELETE", "/accounts/1")]
        [InlineData("GET", "/accounts/changes")]
        public async Task DatabaseError_Returns500(string method, string url)
        {
            _repository.Throw = true;

            var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (method is "PATCH" or "POST")
            {
                request.Content = JsonContent.Create(new { accountName = "Joyful", snam = "TST009" });
            }
            var response = await _client.SendAsync(request, Ct);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
    }
}
