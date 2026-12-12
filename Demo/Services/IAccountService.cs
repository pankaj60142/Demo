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
        Task UpdateAccountNameBySnam(string newAccountName, string snam);
        Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName);
        Task<Account> CreateAccount(string accountName, string snam);
        Task<bool> DeleteAccountBySnam(string snam);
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
