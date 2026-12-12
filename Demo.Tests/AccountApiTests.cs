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
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    public class AccountApiTests
    {
        private readonly FakeAccountRepository _repository = new();
        private readonly HttpClient _client;

        public AccountApiTests()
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

        [Fact]
        public async Task GetAllAccounts_ReturnsEveryAccount()
        {
            var response = await _client.GetAsync("/Account/GetAllAccounts", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var accounts = await response.Content.ReadFromJsonAsync<List<Account>>(TestContext.Current.CancellationToken);
            Assert.Equal(new[] { "TST001", "TST002", "TST003" }, accounts.Select(a => a.Snam));
        }

        [Fact]
        public async Task GetAllAccounts_DatabaseError_Returns500()
        {
            _repository.Throw = true;

            var response = await _client.GetAsync("/Account/GetAllAccounts", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }

        [Theory]
        [InlineData("2")]
        [InlineData("Lucky")]
        [InlineData("TST002")]
        [InlineData("  TST002  ")]
        public async Task GetAccount_FindsByIdNameOrSnam(string search)
        {
            var response = await _client.GetAsync($"/Account/GetAccount?searchParameter={search}", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var account = await response.Content.ReadFromJsonAsync<Account>(TestContext.Current.CancellationToken);
            Assert.Equal(2, account.AccountID);
        }

        [Fact]
        public async Task GetAccount_NoMatch_Returns404()
        {
            var response = await _client.GetAsync("/Account/GetAccount?searchParameter=Nobody", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Theory]
        [InlineData("/Account/GetAccount")]
        [InlineData("/Account/GetAccount?searchParameter=%20%20")]
        public async Task GetAccount_MissingSearch_Returns400(string url)
        {
            var response = await _client.GetAsync(url, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task GetAccount_DatabaseError_Returns500()
        {
            _repository.Throw = true;

            var response = await _client.GetAsync("/Account/GetAccount?searchParameter=1", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }

        [Fact]
        public async Task UpdateAccount_ChangesOnlyThatAccountsName()
        {
            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var account = _repository.Accounts.Single(a => a.Snam == "TST001");
            Assert.Equal("Joyful", account.AccountName);
            Assert.Equal(1, account.AccountID);
            Assert.Equal("Lucky", _repository.Accounts.Single(a => a.Snam == "TST002").AccountName);
        }

        [Fact]
        public async Task UpdateAccount_TrimsInputs()
        {
            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=%20Joyful%20&snam=%20TST001%20", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Joyful", _repository.Accounts.Single(a => a.Snam == "TST001").AccountName);
        }

        [Fact]
        public async Task UpdateAccount_SameName_Returns204WithoutUpdating()
        {
            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=Happy&snam=TST001", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateAccount_UnknownSnam_Returns404()
        {
            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=NOPE", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateAccount_SnamMatchingAnotherAccountsName_DoesNotUpdateWrongAccount()
        {
            // "Lucky" is an AccountName, not a Snam: the update must not find account 2 by its name.
            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=Lucky", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("Lucky", _repository.Accounts.Single(a => a.AccountID == 2).AccountName);
        }

        [Theory]
        [InlineData("/Account/UpdateAccount?snam=TST001")]
        [InlineData("/Account/UpdateAccount?newAccountName=Joyful")]
        [InlineData("/Account/UpdateAccount?newAccountName=%20&snam=TST001")]
        public async Task UpdateAccount_MissingInput_Returns400(string url)
        {
            var response = await _client.PutAsync(url, null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateAccount_NameAtMaxLength_IsAccepted()
        {
            var name = new string('a', Account.AccountNameMaxLength);

            var response = await _client.PutAsync($"/Account/UpdateAccount?newAccountName=%20{name}%20&snam=TST001", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(name, _repository.Accounts.Single(a => a.Snam == "TST001").AccountName);
        }

        [Fact]
        public async Task UpdateAccount_NameTooLong_Returns400WithoutUpdating()
        {
            var name = new string('a', Account.AccountNameMaxLength + 1);

            var response = await _client.PutAsync($"/Account/UpdateAccount?newAccountName={name}&snam=TST001", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("newAccountName must be 240 characters or fewer", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal(0, _repository.UpdateCalls);
            Assert.Equal("Happy", _repository.Accounts.Single(a => a.Snam == "TST001").AccountName);
        }

        [Fact]
        public async Task UpdateAccount_SnamTooLong_Returns400()
        {
            var snam = new string('S', Account.SnamMaxLength + 1);

            var response = await _client.PutAsync($"/Account/UpdateAccount?newAccountName=Joyful&snam={snam}", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("snam must be 50 characters or fewer", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal(0, _repository.UpdateCalls);
        }

        [Fact]
        public async Task UpdateAccount_DatabaseError_Returns500()
        {
            _repository.Throw = true;

            var response = await _client.PutAsync("/Account/UpdateAccount?newAccountName=Joyful&snam=TST001", null, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
    }
}
