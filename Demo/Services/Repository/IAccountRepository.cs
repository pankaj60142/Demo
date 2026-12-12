using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Repository
{
    public interface IAccountRepository
    {
        Task<IEnumerable<Account>> GetAllAccounts();
        ValueTask<Account> GetAccount(string searchInput);
        ValueTask<Account> GetAccountById(int accountId);
        ValueTask<Account> GetAccountBySnam(string snam);
        Task UpdateAccountNameBySnam(string newAccountName, string snam);

        // Adds an account and returns it with its new AccountID.
        // Throws DuplicateSnamException if another account already has this Snam.
        Task<Account> CreateAccount(string accountName, string snam);

        // Returns the number of accounts deleted (0 if none has this Snam).
        Task<int> DeleteAccountBySnam(string snam);
    }
}
