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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    // GET /accounts with search, page and pageSize.
    public class PagingTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        private readonly FakeAccountRepository _repository = new();
        private readonly HttpClient _client;

        public PagingTests()
        {
            // 3 sample accounts plus 9 more: IDs 1 to 12. Added out of order, to check the sorting.
            foreach (var id in new[] { 12, 4, 5, 6, 7, 8, 9, 10, 11 })
            {
                _repository.Accounts.Add(new Account { AccountID = id, AccountName = $"Extra {id}", Snam = $"EXT{id:000}" });
            }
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

        private async Task<(HttpResponseMessage Response, int[] Ids)> Get(string query)
        {
            var response = await _client.GetAsync("/accounts" + query, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var accounts = await response.Content.ReadFromJsonAsync<List<Account>>(Ct);
            return (response, accounts.Select(a => a.AccountID).ToArray());
        }

        private static string Header(HttpResponseMessage response, string name) =>
            response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : null;

        [Fact]
        public async Task NoParameters_ReturnsEveryAccountInIdOrder_WithTheTotal()
        {
            var (response, ids) = await Get("");

            Assert.Equal(Enumerable.Range(1, 12), ids);
            Assert.Equal("12", Header(response, "X-Total-Count"));
            Assert.Null(Header(response, "Link"));
        }

        [Fact]
        public async Task Pages_SplitTheAccounts_WithLinks()
        {
            var (first, firstIds) = await Get("?pageSize=5");
            var (second, secondIds) = await Get("?page=2&pageSize=5");
            var (third, thirdIds) = await Get("?page=3&pageSize=5");

            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, firstIds);
            Assert.Equal(new[] { 6, 7, 8, 9, 10 }, secondIds);
            Assert.Equal(new[] { 11, 12 }, thirdIds);
            Assert.All(new[] { first, second, third }, r => Assert.Equal("12", Header(r, "X-Total-Count")));

            Assert.Equal(
                "</accounts?page=1&pageSize=5>; rel=\"first\", </accounts?page=2&pageSize=5>; rel=\"next\", </accounts?page=3&pageSize=5>; rel=\"last\"",
                Header(first, "Link"));
            Assert.Equal(
                "</accounts?page=1&pageSize=5>; rel=\"first\", </accounts?page=1&pageSize=5>; rel=\"prev\", " +
                "</accounts?page=3&pageSize=5>; rel=\"next\", </accounts?page=3&pageSize=5>; rel=\"last\"",
                Header(second, "Link"));
            Assert.Equal(
                "</accounts?page=1&pageSize=5>; rel=\"first\", </accounts?page=2&pageSize=5>; rel=\"prev\", </accounts?page=3&pageSize=5>; rel=\"last\"",
                Header(third, "Link"));
        }

        [Fact]
        public async Task PageOnly_UsesTheDefaultPageSize()
        {
            var (response, ids) = await Get("?page=1");

            Assert.Equal(12, ids.Length); // fewer than the default of 100
            Assert.Contains("pageSize=100", Header(response, "Link"));
        }

        [Fact]
        public async Task PagePastTheEnd_IsAnEmptyList()
        {
            var (response, ids) = await Get("?page=9&pageSize=5");

            Assert.Empty(ids);
            Assert.Equal("12", Header(response, "X-Total-Count"));
            Assert.Contains("</accounts?page=3&pageSize=5>; rel=\"prev\"", Header(response, "Link"));
            Assert.DoesNotContain("rel=\"next\"", Header(response, "Link"));
        }

        [Fact]
        public async Task HugePage_DoesNotOverflow()
        {
            var (_, ids) = await Get($"?page={int.MaxValue}&pageSize=500");

            Assert.Empty(ids);
        }

        [Theory]
        [InlineData("?search=extra 1", new[] { 10, 11, 12 })]       // part of the name, any case
        [InlineData("?search=tst", new[] { 1, 2, 3 })]              // part of the Snam
        [InlineData("?search=  LUCKY  ", new[] { 2 })]              // trimmed
        [InlineData("?search=7", new[] { 7 })]                      // the AccountID, or a name/Snam containing 7
        [InlineData("?search=nobody", new int[0])]
        public async Task Search_FindsEveryMatch(string query, int[] expected)
        {
            var (response, ids) = await Get(query);

            Assert.Equal(expected, ids);
            Assert.Equal(expected.Length.ToString(), Header(response, "X-Total-Count"));
        }

        [Fact]
        public async Task SearchAndPage_TheLinksKeepTheSearch()
        {
            var (response, ids) = await Get("?search=EXT&pageSize=4&page=2");

            Assert.Equal(new[] { 8, 9, 10, 11 }, ids);
            Assert.Equal("9", Header(response, "X-Total-Count"));
            Assert.Contains("</accounts?search=EXT&page=3&pageSize=4>; rel=\"next\"", Header(response, "Link"));
        }

        [Theory]
        [InlineData("?page=0", "page")]
        [InlineData("?page=-1&pageSize=5", "page")]
        [InlineData("?pageSize=0", "pageSize")]
        [InlineData("?pageSize=501", "pageSize")]
        public async Task BadPaging_Is400(string query, string field)
        {
            var response = await _client.GetAsync("/accounts" + query, Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty(field, out _));
        }

        [Fact]
        public async Task TooLongSearch_Is400()
        {
            var response = await _client.GetAsync("/accounts?search=" + new string('a', 241), Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task OldEndpoint_StillReturnsEverything()
        {
            var accounts = await _client.GetFromJsonAsync<List<Account>>("/Account/GetAllAccounts", Ct);

            Assert.Equal(12, accounts.Count);
        }
    }
}
