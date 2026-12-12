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

        public Task UpdateAccountNameBySnam(string newAccountName, string snam) =>
            _accountRepository.UpdateAccountNameBySnam(newAccountName, snam);

        // Changes only AccountName for the account with this Snam. Expects inputs already
        // checked with AccountInput. Used by both the old and the new endpoints.
        public async Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName)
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

            await _accountRepository.UpdateAccountNameBySnam(newAccountName, account.Snam);
            account.AccountName = newAccountName;
            return new UpdateAccountNameResult(UpdateOutcome.Updated, account);
        }
    }
}
