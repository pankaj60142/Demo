using System.Collections.Generic;
using System.Threading.Tasks;

namespace Demo.Services.Services
{
    public interface IAccountService
    {
        Task<IEnumerable<Account>> GetAllAccounts();
        ValueTask<Account> GetAccount(string searchInput);
        ValueTask<Account> GetAccountById(int accountId);
        ValueTask<Account> GetAccountBySnam(string snam);
        // changedBy: the name of the API key making the change, for the audit trail.
        Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName, string changedBy);
        Task<Account> CreateAccount(string accountName, string snam, string changedBy);
        Task<bool> DeleteAccountBySnam(string snam, string changedBy);
        Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit);
    }

    public enum UpdateOutcome
    {
        NotFound,
        Unchanged,
        Updated,
    }

    // Account is the account after the update (null when NotFound).
    public record UpdateAccountNameResult(UpdateOutcome Outcome, Account Account);
}
