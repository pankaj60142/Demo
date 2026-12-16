using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Repository
{
    // Keeps accounts in memory instead of SQL Server. Used when Database:Provider is "InMemory".
    // Data starts with the sample rows from the README and is lost when the app stops.
    // Matching follows SQL Server's default (case-insensitive) collation, like the queries in DataContext.
    public class InMemoryAccountRepository : IAccountRepository
    {
        private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
        private readonly object _lock = new();
        private int _nextId = 4; // like an IDENTITY column: IDs of deleted accounts aren't reused
        private readonly List<AccountChange> _changes = new(); // the audit trail, oldest first
        private readonly List<Account> _accounts = new()
        {
            new Account { AccountID = 1, AccountName = "Happy", Snam = "TST001" },
            new Account { AccountID = 2, AccountName = "Lucky", Snam = "TST002" },
            new Account { AccountID = 3, AccountName = "Good", Snam = "TST003" },
        };

        public Task<IEnumerable<Account>> GetAllAccounts()
        {
            lock (_lock)
            {
                return Task.FromResult<IEnumerable<Account>>(_accounts.Select(Copy).ToList());
            }
        }

        public Task<AccountPage> FindAccounts(string search, int skip, int take)
        {
            lock (_lock)
            {
                var matches = _accounts.Where(a => Matches(a, search)).OrderBy(a => a.AccountID).ToList();
                return Task.FromResult(new AccountPage(matches.Skip(skip).Take(take).Select(Copy).ToList(), matches.Count));
            }
        }

        // Like FindAccounts' SQL: part of the name or Snam (ignoring case), or the whole AccountID.
        public static bool Matches(Account account, string search) =>
            search is null
            || (account.AccountName ?? "").Contains(search, StringComparison.OrdinalIgnoreCase)
            || (account.Snam ?? "").Contains(search, StringComparison.OrdinalIgnoreCase)
            || account.AccountID.ToString(System.Globalization.CultureInfo.InvariantCulture) == search;

        public ValueTask<Account> GetAccount(string searchInput)
        {
            lock (_lock)
            {
                var match = _accounts.FirstOrDefault(a =>
                    IgnoreCase.Equals(a.AccountID.ToString(), searchInput) ||
                    IgnoreCase.Equals(a.AccountName, searchInput) ||
                    IgnoreCase.Equals(a.Snam, searchInput));
                return ValueTask.FromResult(Copy(match));
            }
        }

        public ValueTask<Account> GetAccountById(int accountId)
        {
            lock (_lock)
            {
                return ValueTask.FromResult(Copy(_accounts.FirstOrDefault(a => a.AccountID == accountId)));
            }
        }

        public ValueTask<Account> GetAccountBySnam(string snam)
        {
            lock (_lock)
            {
                return ValueTask.FromResult(Copy(_accounts.FirstOrDefault(a => IgnoreCase.Equals(a.Snam, snam))));
            }
        }

        public Task<int> UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy, string expectedAccountName = null) =>
            Rename(a => IgnoreCase.Equals(a.Snam, snam), newAccountName, changedBy, expectedAccountName);

        public Task<int> UpdateAccountNameById(string newAccountName, int accountId, string changedBy, string expectedAccountName = null) =>
            Rename(a => a.AccountID == accountId, newAccountName, changedBy, expectedAccountName);

        private Task<int> Rename(Func<Account, bool> which, string newAccountName, string changedBy, string expectedAccountName)
        {
            lock (_lock)
            {
                var renamed = _accounts.Where(a => which(a) && (expectedAccountName is null || a.AccountName == expectedAccountName)).ToList();
                foreach (var account in renamed)
                {
                    AddChange(changedBy, AccountChange.Renamed, account, account.AccountName, newAccountName);
                    account.AccountName = newAccountName;
                }
                return Task.FromResult(renamed.Count);
            }
        }

        public Task<Account> CreateAccount(string accountName, string snam, string changedBy)
        {
            lock (_lock)
            {
                // Like the UQ_ACCOUNTS_Snam constraint in SQL Server.
                if (_accounts.Any(a => IgnoreCase.Equals(a.Snam, snam)))
                {
                    throw new DuplicateSnamException(snam);
                }
                var account = new Account { AccountID = _nextId++, AccountName = accountName, Snam = snam };
                _accounts.Add(account);
                AddChange(changedBy, AccountChange.Created, account, null, accountName);
                return Task.FromResult(Copy(account));
            }
        }

        public Task<int> DeleteAccountBySnam(string snam, string changedBy, string expectedAccountName = null) =>
            Delete(a => IgnoreCase.Equals(a.Snam, snam), changedBy, expectedAccountName);

        public Task<int> DeleteAccountById(int accountId, string changedBy, string expectedAccountName = null) =>
            Delete(a => a.AccountID == accountId, changedBy, expectedAccountName);

        private Task<int> Delete(Func<Account, bool> which, string changedBy, string expectedAccountName)
        {
            lock (_lock)
            {
                var deleted = _accounts.Where(a => which(a) && (expectedAccountName is null || a.AccountName == expectedAccountName)).ToList();
                foreach (var account in deleted)
                {
                    AddChange(changedBy, AccountChange.Deleted, account, account.AccountName, null);
                    _accounts.Remove(account);
                }
                return Task.FromResult(deleted.Count);
            }
        }

        public Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit)
        {
            lock (_lock)
            {
                var changes = _changes.Where(c => snam is null || IgnoreCase.Equals(c.Snam, snam))
                                      .OrderByDescending(c => c.Id)
                                      .Take(limit)
                                      .Select(Copy)
                                      .ToList();
                return Task.FromResult<IEnumerable<AccountChange>>(changes);
            }
        }

        // Call while holding _lock.
        private void AddChange(string changedBy, string action, Account account, string oldName, string newName) =>
            _changes.Add(new AccountChange
            {
                Id = _changes.Count + 1,
                ChangedAt = DateTime.UtcNow,
                ChangedBy = changedBy,
                Action = action,
                AccountID = account.AccountID,
                Snam = account.Snam,
                OldAccountName = oldName,
                NewAccountName = newName,
            });

        private static AccountChange Copy(AccountChange c) => new()
        {
            Id = c.Id, ChangedAt = c.ChangedAt, ChangedBy = c.ChangedBy, Action = c.Action,
            AccountID = c.AccountID, Snam = c.Snam, OldAccountName = c.OldAccountName, NewAccountName = c.NewAccountName,
        };

        // Hand out copies so callers can't change the stored data without going through Update.
        private static Account Copy(Account account) =>
            account is null ? null : new Account { AccountID = account.AccountID, AccountName = account.AccountName, Snam = account.Snam };
    }
}
