using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Demo.Services.Services
{
    public interface IAccountService
    {
        Task<IEnumerable<Account>> GetAllAccounts();
        Task<AccountPage> FindAccounts(string search, int skip, int take);
        ValueTask<Account> GetAccount(string searchInput);
        ValueTask<Account> GetAccountById(int accountId);
        ValueTask<Account> GetAccountBySnam(string snam);
        // changedBy: the name of the API key making the change, for the audit trail.
        // precondition: when given, the change is made only if it accepts the account as it is
        // (If-Match). It's checked again by the database, so a change made in between isn't overwritten.
        Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName, string changedBy, Func<Account, bool> precondition = null);
        Task<UpdateAccountNameResult> UpdateAccountNameById(int accountId, string newAccountName, string changedBy, Func<Account, bool> precondition = null);
        Task<Account> CreateAccount(string accountName, string snam, string changedBy);
        Task<DeleteAccountResult> DeleteAccountBySnam(string snam, string changedBy, Func<Account, bool> precondition = null);
        Task<DeleteAccountResult> DeleteAccountById(int accountId, string changedBy, Func<Account, bool> precondition = null);
        Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit);
    }

    public enum UpdateOutcome
    {
        NotFound,
        Unchanged,
        Updated,
        PreconditionFailed,
    }

    // Account is the account after the update, or as it is now when PreconditionFailed (null when NotFound).
    public record UpdateAccountNameResult(UpdateOutcome Outcome, Account Account);

    public enum DeleteOutcome
    {
        NotFound,
        Deleted,
        PreconditionFailed,
    }

    // Account is the account as it is now when PreconditionFailed, otherwise null.
    public record DeleteAccountResult(DeleteOutcome Outcome, Account Account = null);
}
