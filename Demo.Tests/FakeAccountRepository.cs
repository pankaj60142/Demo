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
                a.AccountID.ToString() == searchInput || a.AccountName == searchInput || a.Snam == searchInput);
            return ValueTask.FromResult(match);
        }

        public ValueTask<Account> GetAccountBySnam(string snam)
        {
            ThrowIfRequested();
            return ValueTask.FromResult(Accounts.FirstOrDefault(a => a.Snam == snam));
        }

        public Task UpdateAccountNameBySnam(string newAccountName, string snam)
        {
            ThrowIfRequested();
            UpdateCalls++;
            foreach (var account in Accounts.Where(a => a.Snam == snam))
            {
                account.AccountName = newAccountName;
            }
            return Task.CompletedTask;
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
