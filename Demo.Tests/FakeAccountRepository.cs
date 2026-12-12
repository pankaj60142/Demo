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

        public bool Throw { get; set; }
        public int UpdateCalls { get; private set; }

        public Task<IEnumerable<Account>> GetAllAccounts()
        {
            ThrowIfRequested();
            return Task.FromResult<IEnumerable<Account>>(Accounts.ToList());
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

        public Task UpdateAccountNameBySnam(string newAccountName, string snam)
        {
            ThrowIfRequested();
            UpdateCalls++;
            foreach (var account in Accounts.Where(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase)))
            {
                account.AccountName = newAccountName;
            }
            return Task.CompletedTask;
        }

        public Task<Account> CreateAccount(string accountName, string snam)
        {
            ThrowIfRequested();
            if (Accounts.Any(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DuplicateSnamException(snam);
            }
            var account = new Account { AccountID = Accounts.Max(a => a.AccountID) + 1, AccountName = accountName, Snam = snam };
            Accounts.Add(account);
            return Task.FromResult(account);
        }

        public Task<int> DeleteAccountBySnam(string snam)
        {
            ThrowIfRequested();
            return Task.FromResult(Accounts.RemoveAll(a => string.Equals(a.Snam, snam, StringComparison.OrdinalIgnoreCase)));
        }

        private void ThrowIfRequested()
        {
            if (Throw)
            {
                throw new InvalidOperationException("Simulated database failure");
            }
        }
    }
}
