using Demo.Services.Repository;
using Demo.Services.Services;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Demo.Services
{
    public class AccountService : IAccountService
    {
        private readonly IAccountRepository _accountRepository;

        public AccountService(IAccountRepository accountRepository)
        {
            _accountRepository = accountRepository;
        }

        public Task<IEnumerable<Account>> GetAllAccounts() => _accountRepository.GetAllAccounts();

        public ValueTask<Account> GetAccount(string searchInput) => _accountRepository.GetAccount(searchInput);

        public ValueTask<Account> GetAccountById(int accountId) => _accountRepository.GetAccountById(accountId);

        public ValueTask<Account> GetAccountBySnam(string snam) => _accountRepository.GetAccountBySnam(snam);

        // Changes only AccountName for the account with this Snam. Expects inputs already
        // checked with AccountInput. Used by both the old and the new endpoints.
        public async Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName, string changedBy)
        {
            var account = await _accountRepository.GetAccountBySnam(snam);
            if (account is null)
            {
                return new UpdateAccountNameResult(UpdateOutcome.NotFound, null);
            }

            if (string.Equals(account.AccountName?.Trim(), newAccountName))
            {
                return new UpdateAccountNameResult(UpdateOutcome.Unchanged, account);
            }

            await _accountRepository.UpdateAccountNameBySnam(newAccountName, account.Snam, changedBy);
            account.AccountName = newAccountName;
            return new UpdateAccountNameResult(UpdateOutcome.Updated, account);
        }

        // Adds an account. Expects inputs already checked with AccountInput.
        // Throws DuplicateSnamException if the Snam is taken (ignoring case).
        public async Task<Account> CreateAccount(string accountName, string snam, string changedBy)
        {
            // Checked here as well as by the database's unique constraint, so a database
            // that hasn't been upgraded yet (see "Demo DB Upgrade.sql") still gets no duplicates
            // from the API. The constraint covers two requests racing each other.
            if (await _accountRepository.GetAccountBySnam(snam) is not null)
            {
                throw new DuplicateSnamException(snam);
            }
            return await _accountRepository.CreateAccount(accountName, snam, changedBy);
        }

        // Returns false if no account has this Snam.
        public async Task<bool> DeleteAccountBySnam(string snam, string changedBy) =>
            await _accountRepository.DeleteAccountBySnam(snam, changedBy) > 0;

        public Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit) =>
            _accountRepository.GetAccountChanges(snam, limit);
    }
}
