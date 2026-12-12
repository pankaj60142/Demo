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
        // The methods that change accounts also add a row to the audit trail for each account changed,
        // naming changedBy (the API key's name). The change and its audit rows are saved together or not at all.

        Task UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy);

        // Adds an account and returns it with its new AccountID.
        // Throws DuplicateSnamException if another account already has this Snam.
        Task<Account> CreateAccount(string accountName, string snam, string changedBy);

        // Returns the number of accounts deleted (0 if none has this Snam).
        Task<int> DeleteAccountBySnam(string snam, string changedBy);

        // The audit trail, newest first: every account's changes, or only those for this Snam.
        Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit);
    }
}
