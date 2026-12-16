using Demo.Services.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Tests
{
    // In-memory stand-in for the SQL Server repository, mirroring the SQL in DataContext.
    public class FakeAccountRepository : IAccountRepository
    {
        public List<Account> Accounts { get; } = new()
        {
            new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" },
            new Account { AccountID = 2, AccountName = "Lucky", Snam = "TST002" },
            new Account { AccountID = 3, AccountName = "Good", Snam = "TST003" },
        };

        // Every change made through this repository, oldest first.
        public List<AccountChange> Changes { get; } = new();

        public bool Throw { get; set; }
        public int UpdateCalls { get; private set; }

        public Task<IEnumerable<Account>> GetAllAccounts()
        {
            ThrowIfRequested();
            return Task.FromResult<IEnumerable<Account>>(Accounts.ToList());
        }

        public Task<AccountPage> FindAccounts(string search, int skip, int take)
        {
            ThrowIfRequested();
            var matches = Accounts.Where(a => InMemoryAccountRepository.Matches(a, search)).OrderBy(a => a.AccountID).ToList();
            return Task.FromResult(new AccountPage(matches.Skip(skip).Take(take).ToList(), matches.Count));
        }

        public ValueTask<Account> GetAccount(string searchInput)
        {
            ThrowIfRequested();
            var match = Accounts.FirstOrDefault(a =>
                a.AccountID.ToString() == searchInput ||
                string.Equals(a.AccountName, searchInput, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Snam, searchInput, StringComparison.OrdinalIgnoreCase));
            return ValueTask.FromResult(match);
        }

        public ValueTask<Account> GetAccountById(int accountId)
        {
            ThrowIfRequested();
            return ValueTask.FromResult(Accounts.FirstOrDefault(a => a.AccountID == accountId));
        }

        public ValueTask<Account> GetAccountBySnam(string snam)
        {
            ThrowIfRequested();
            return ValueTask.FromResult(Accounts.FirstOrDefault(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<int> UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy, string expectedAccountName = null) =>
            Rename(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase), newAccountName, changedBy, expectedAccountName);

        public Task<int> UpdateAccountNameById(string newAccountName, int accountId, string changedBy, string expectedAccountName = null) =>
            Rename(a => a.AccountID == accountId, newAccountName, changedBy, expectedAccountName);

        private Task<int> Rename(Func<Account, bool> which, string newAccountName, string changedBy, string expectedAccountName)
        {
            ThrowIfRequested();
            UpdateCalls++;
            var renamed = Accounts.Where(a => which(a) && (expectedAccountName is null || a.AccountName == expectedAccountName)).ToList();
            foreach (var account in renamed)
            {
                AddChange(changedBy, AccountChange.Renamed, account, account.AccountName, newAccountName);
                account.AccountName = newAccountName;
            }
            return Task.FromResult(renamed.Count);
        }

        public Task<Account> CreateAccount(string accountName, string snam, string changedBy)
        {
            ThrowIfRequested();
            if (Accounts.Any(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DuplicateSnamException(snam);
            }
            var account = new Account { AccountID = Accounts.Max(a => a.AccountID) + 1, AccountName = accountName, Snam = snam };
            Accounts.Add(account);
            AddChange(changedBy, AccountChange.Created, account, null, accountName);
            return Task.FromResult(account);
        }

        public Task<int> DeleteAccountBySnam(string snam, string changedBy, string expectedAccountName = null) =>
            Delete(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase), changedBy, expectedAccountName);

        public Task<int> DeleteAccountById(int accountId, string changedBy, string expectedAccountName = null) =>
            Delete(a => a.AccountID == accountId, changedBy, expectedAccountName);

        private Task<int> Delete(Func<Account, bool> which, string changedBy, string expectedAccountName)
        {
            ThrowIfRequested();
            var deleted = Accounts.Where(a => which(a) && (expectedAccountName is null || a.AccountName == expectedAccountName)).ToList();
            foreach (var account in deleted)
            {
                AddChange(changedBy, AccountChange.Deleted, account, account.AccountName, null);
                Accounts.Remove(account);
            }
            return Task.FromResult(deleted.Count);
        }

        public Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit)
        {
            ThrowIfRequested();
            return Task.FromResult<IEnumerable<AccountChange>>(Changes
                .Where(c => snam is null || string.Equals(c.Snam, snam, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.Id).Take(limit).ToList());
        }

        private void AddChange(string changedBy, string action, Account account, string oldName, string newName) =>
            Changes.Add(new AccountChange
            {
                Id = Changes.Count + 1, ChangedAt = DateTime.UtcNow, ChangedBy = changedBy, Action = action,
                AccountID = account.AccountID, Snam = account.Snam, OldAccountName = oldName, NewAccountName = newName,
            });

        private void ThrowIfRequested()
        {
            if (Throw)
            {
                throw new InvalidOperationException("Simulated database failure");
            }
        }
    }
}
