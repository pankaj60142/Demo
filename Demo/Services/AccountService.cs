using Demo.Services.Repository;
using Demo.Services.Services;
using System;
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

        public Task<AccountPage> FindAccounts(string search, int skip, int take) => _accountRepository.FindAccounts(search, skip, take);

        public ValueTask<Account> GetAccount(string searchInput) => _accountRepository.GetAccount(searchInput);

        public ValueTask<Account> GetAccountById(int accountId) => _accountRepository.GetAccountById(accountId);

        public ValueTask<Account> GetAccountBySnam(string snam) => _accountRepository.GetAccountBySnam(snam);

        // Changes only AccountName for the account with this Snam. Expects inputs already
        // checked with AccountInput. Used by both the old and the new endpoints.
        public async Task<UpdateAccountNameResult> UpdateAccountName(string snam, string newAccountName, string changedBy,
            Func<Account, bool> precondition = null)
        {
            var account = await _accountRepository.GetAccountBySnam(snam);
            if (account is null)
            {
                return new UpdateAccountNameResult(UpdateOutcome.NotFound, null);
            }
            if (precondition is not null && !precondition(account))
            {
                return new UpdateAccountNameResult(UpdateOutcome.PreconditionFailed, account);
            }

            if (string.Equals(account.AccountName?.Trim(), newAccountName))
            {
                return new UpdateAccountNameResult(UpdateOutcome.Unchanged, account);
            }

            // With a precondition, the database renames the account only if its name is still the one checked above.
            var expectedName = precondition is null ? null : account.AccountName;
            if (await _accountRepository.UpdateAccountNameBySnam(newAccountName, account.Snam, changedBy, expectedName) == 0)
            {
                // Changed or deleted since it was read.
                var now = await _accountRepository.GetAccountBySnam(snam);
                return now is null
                    ? new UpdateAccountNameResult(UpdateOutcome.NotFound, null)
                    : new UpdateAccountNameResult(UpdateOutcome.PreconditionFailed, now);
            }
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

        public async Task<DeleteAccountResult> DeleteAccountBySnam(string snam, string changedBy, Func<Account, bool> precondition = null)
        {
            if (precondition is null)
            {
                return new DeleteAccountResult(await _accountRepository.DeleteAccountBySnam(snam, changedBy) > 0
                    ? DeleteOutcome.Deleted
                    : DeleteOutcome.NotFound);
            }

            var account = await _accountRepository.GetAccountBySnam(snam);
            if (account is null)
            {
                return new DeleteAccountResult(DeleteOutcome.NotFound);
            }
            if (!precondition(account))
            {
                return new DeleteAccountResult(DeleteOutcome.PreconditionFailed, account);
            }
            // The database deletes the account only if its name is still the one checked above.
            if (await _accountRepository.DeleteAccountBySnam(account.Snam, changedBy, account.AccountName) == 0)
            {
                var now = await _accountRepository.GetAccountBySnam(snam);
                return now is null
                    ? new DeleteAccountResult(DeleteOutcome.NotFound)
                    : new DeleteAccountResult(DeleteOutcome.PreconditionFailed, now);
            }
            return new DeleteAccountResult(DeleteOutcome.Deleted);
        }

        public Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit) =>
            _accountRepository.GetAccountChanges(snam, limit);
    }
}
