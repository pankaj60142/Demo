using Demo.Services.Repository;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Demo.Tests
{
    public class InMemoryAccountRepositoryTests
    {
        private readonly InMemoryAccountRepository _repository = new();

        [Fact]
        public async Task StartsWithTheSampleAccounts()
        {
            var accounts = await _repository.GetAllAccounts();

            Assert.Equal(new[] { "Happy", "Lucky", "Good" }, accounts.Select(a => a.AccountName));
            Assert.Equal(new[] { "TST001", "TST002", "TST003" }, accounts.Select(a => a.Snam));
        }

        [Theory]
        [InlineData("3")]
        [InlineData("Good")]
        [InlineData("good")]
        [InlineData("TST003")]
        [InlineData("tst003")]
        public async Task GetAccount_MatchesIdNameOrSnam_IgnoringCase(string search)
        {
            var account = await _repository.GetAccount(search);

            Assert.Equal(3, account.AccountID);
        }

        [Fact]
        public async Task GetAccount_NoMatch_ReturnsNull()
        {
            Assert.Null(await _repository.GetAccount("Nobody"));
        }

        [Fact]
        public async Task GetAccountBySnam_DoesNotMatchNamesOrIds()
        {
            Assert.Null(await _repository.GetAccountBySnam("Lucky"));
            Assert.Null(await _repository.GetAccountBySnam("2"));
            Assert.Equal(2, (await _repository.GetAccountBySnam("tst002")).AccountID);
        }

        [Fact]
        public async Task UpdateAccountNameBySnam_ChangesOnlyThatAccount()
        {
            await _repository.UpdateAccountNameBySnam("Joyful", "TST001");

            var accounts = (await _repository.GetAllAccounts()).ToList();
            Assert.Equal("Joyful", accounts.Single(a => a.Snam == "TST001").AccountName);
            Assert.Equal("Lucky", accounts.Single(a => a.Snam == "TST002").AccountName);
            Assert.Equal("Good", accounts.Single(a => a.Snam == "TST003").AccountName);
        }

        [Fact]
        public async Task ReturnedAccountsAreCopies()
        {
            var account = await _repository.GetAccountBySnam("TST001");
            account.AccountName = "Changed outside the repository";

            Assert.Equal("Happy", (await _repository.GetAccountBySnam("TST001")).AccountName);
        }

        [Fact]
        public async Task CreateAccount_AddsItWithTheNextId()
        {
            var account = await _repository.CreateAccount("Brave", "TST004");

            Assert.Equal((4, "Brave", "TST004"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal(4, (await _repository.GetAccountBySnam("tst004")).AccountID);
        }

        [Theory]
        [InlineData("TST001")]
        [InlineData("tst001")]
        public async Task CreateAccount_SnamTaken_Throws(string snam)
        {
            var ex = await Assert.ThrowsAsync<DuplicateSnamException>(() => _repository.CreateAccount("Brave", snam));

            Assert.Equal(snam, ex.Snam);
            Assert.Equal(3, (await _repository.GetAllAccounts()).Count());
        }

        [Fact]
        public async Task DeleteAccountBySnam_RemovesOnlyThatAccount()
        {
            Assert.Equal(1, await _repository.DeleteAccountBySnam("tst002"));
            Assert.Equal(0, await _repository.DeleteAccountBySnam("TST002"));

            Assert.Equal(new[] { "TST001", "TST003" }, (await _repository.GetAllAccounts()).Select(a => a.Snam));
        }

        [Fact]
        public async Task DeletedIdsAreNotReused()
        {
            var first = await _repository.CreateAccount("Brave", "TST004");
            await _repository.DeleteAccountBySnam("TST004");

            var second = await _repository.CreateAccount("Brave", "TST004");

            Assert.Equal(first.AccountID + 1, second.AccountID);
        }
    }
}
