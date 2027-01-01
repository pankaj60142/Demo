using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Repository
{
    // Where accounts are kept: SQL Server (AccountRepository) or memory (InMemoryAccountRepository),
    // chosen by the Database:Provider setting.
    public interface IAccountRepository
    {
        Task<IEnumerable<Account>> GetAllAccounts();

        // Accounts in AccountID order, skipping the first skip and returning at most take, and how many match in all.
        // search: null for every account; otherwise accounts whose name or Snam contains it (ignoring case),
        // or whose AccountID is it.
        Task<AccountPage> FindAccounts(string search, int skip, int take);
        ValueTask<Account> GetAccount(string searchInput);
        ValueTask<Account> GetAccountById(int accountId);
        ValueTask<Account> GetAccountBySnam(string snam);
        // The methods that change accounts also add a row to the audit trail for each account changed,
        // naming changedBy (the API key's name). The change and its audit rows are saved together or not at all.

        // expectedAccountName: when given, only an account that still has exactly this name is changed,
        // so a change made by someone else in the meantime isn't overwritten (If-Match).

        // Returns the number of accounts renamed.
        Task<int> UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy, string expectedAccountName = null);
        Task<int> UpdateAccountNameById(string newAccountName, int accountId, string changedBy, string expectedAccountName = null);

        // Adds an account and returns it with its new AccountID.
        // Throws DuplicateSnamException if another account already has this Snam.
        Task<Account> CreateAccount(string accountName, string snam, string changedBy);

        // Returns the number of accounts deleted (0 if none has this Snam).
        Task<int> DeleteAccountBySnam(string snam, string changedBy, string expectedAccountName = null);

        // Returns the number of accounts deleted (0 if none has this AccountID).
        Task<int> DeleteAccountById(int accountId, string changedBy, string expectedAccountName = null);

        // The audit trail, newest first: every account's changes, or only those for this Snam.
        Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit);
    }
}
