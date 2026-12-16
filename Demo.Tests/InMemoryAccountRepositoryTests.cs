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
            await _repository.UpdateAccountNameBySnam("Joyful", "TST001", "tester");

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
            var account = await _repository.CreateAccount("Brave", "TST004", "tester");

            Assert.Equal((4, "Brave", "TST004"), (account.AccountID, account.AccountName, account.Snam));
            Assert.Equal(4, (await _repository.GetAccountBySnam("tst004")).AccountID);
        }

        [Theory]
        [InlineData("TST001")]
        [InlineData("tst001")]
        public async Task CreateAccount_SnamTaken_Throws(string snam)
        {
            var ex = await Assert.ThrowsAsync<DuplicateSnamException>(() => _repository.CreateAccount("Brave", snam, "tester"));

            Assert.Equal(snam, ex.Snam);
            Assert.Equal(3, (await _repository.GetAllAccounts()).Count());
        }

        [Fact]
        public async Task DeleteAccountBySnam_RemovesOnlyThatAccount()
        {
            Assert.Equal(1, await _repository.DeleteAccountBySnam("tst002", "tester"));
            Assert.Equal(0, await _repository.DeleteAccountBySnam("TST002", "tester"));

            Assert.Equal(new[] { "TST001", "TST003" }, (await _repository.GetAllAccounts()).Select(a => a.Snam));
        }

        [Fact]
        public async Task DeletedIdsAreNotReused()
        {
            var first = await _repository.CreateAccount("Brave", "TST004", "tester");
            await _repository.DeleteAccountBySnam("TST004", "tester");

            var second = await _repository.CreateAccount("Brave", "TST004", "tester");

            Assert.Equal(first.AccountID + 1, second.AccountID);
        }

        [Fact]
        public async Task Changes_AreRecordedNewestFirst()
        {
            await _repository.CreateAccount("Brave", "TST004", "app-one");
            await _repository.UpdateAccountNameBySnam("Braver", "tst004", "app-two");
            await _repository.DeleteAccountBySnam("TST004", "app-one");

            var changes = (await _repository.GetAccountChanges(null, 10)).ToList();

            Assert.Equal(new[] { (3, AccountChange.Deleted, "app-one"), (2, AccountChange.Renamed, "app-two"), (1, AccountChange.Created, "app-one") },
                changes.Select(c => (c.Id, c.Action, c.ChangedBy)));
            Assert.Equal(("Brave", "Braver"), (changes[1].OldAccountName, changes[1].NewAccountName));
            Assert.All(changes, c => Assert.Equal(System.DateTimeKind.Utc, c.ChangedAt.Kind));
        }

        [Fact]
        public async Task GetAccountChanges_FiltersBySnamIgnoringCase_AndLimits()
        {
            await _repository.UpdateAccountNameBySnam("A", "TST001", "app");
            await _repository.UpdateAccountNameBySnam("B", "TST002", "app");
            await _repository.UpdateAccountNameBySnam("C", "TST001", "app");

            Assert.Equal(new[] { "C", "A" }, (await _repository.GetAccountChanges("tst001", 10)).Select(c => c.NewAccountName));
            Assert.Equal(new[] { "C" }, (await _repository.GetAccountChanges(null, 1)).Select(c => c.NewAccountName));
        }

        [Fact]
        public async Task ById_RenamesAndDeletesOnlyThatAccount_WhenTheNameStillMatches()
        {
            Assert.Equal(0, await _repository.UpdateAccountNameById("Luckier", 99, "app"));
            Assert.Equal(0, await _repository.UpdateAccountNameById("Luckier", 2, "app", expectedAccountName: "lucky"));
            Assert.Equal(1, await _repository.UpdateAccountNameById("Luckier", 2, "app", expectedAccountName: "Lucky"));
            Assert.Equal(0, await _repository.DeleteAccountById(2, "app", expectedAccountName: "Lucky"));
            Assert.Equal(1, await _repository.DeleteAccountById(2, "app"));
            Assert.Equal(0, await _repository.DeleteAccountById(2, "app"));

            Assert.Equal(new[] { "Happy", "Good" }, (await _repository.GetAllAccounts()).Select(a => a.AccountName));
            Assert.Equal(new[] { (AccountChange.Deleted, "TST002", "Luckier"), (AccountChange.Renamed, "TST002", "Lucky") },
                (await _repository.GetAccountChanges(null, 10)).Select(c => (c.Action, c.Snam, c.OldAccountName)));
        }
    }
}
