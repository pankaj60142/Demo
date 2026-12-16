using Dapper;
using Demo.Services.Queries;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Repository
{
    public class AccountRepository : BaseRepository, IAccountRepository
    {
        private readonly IDataContext _dataContext;

        public AccountRepository(IConfiguration configuration, IDataContext dataContext) : base(configuration)
        {
            _dataContext = dataContext;
        }

        public async Task<IEnumerable<Account>> GetAllAccounts()
        {
            return await WithConnection(async conn => await conn.QueryAsync<Account>(_dataContext.GetAllAccounts));
        }

        public async Task<AccountPage> FindAccounts(string search, int skip, int take)
        {
            return await WithConnection(async conn =>
            {
                using var results = await conn.QueryMultipleAsync(_dataContext.FindAccounts,
                    new { Search = search, Pattern = search is null ? null : "%" + EscapeLike(search) + "%", Skip = skip, Take = take });
                var total = await results.ReadSingleAsync<int>();
                var accounts = (await results.ReadAsync<Account>()).ToList();
                return new AccountPage(accounts, total);
            });
        }

        // So %, _ and [ in a search are matched as themselves.
        private static string EscapeLike(string text) =>
            text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

        public async ValueTask<Account> GetAccount(string searchInput)
        {
            return await WithConnection(async conn =>
                await conn.QueryFirstOrDefaultAsync<Account>(_dataContext.GetAccount, new { SearchInput = searchInput }));
        }

        public async ValueTask<Account> GetAccountById(int accountId)
        {
            return await WithConnection(async conn =>
                await conn.QueryFirstOrDefaultAsync<Account>(_dataContext.GetAccountById, new { AccountID = accountId }));
        }

        public async ValueTask<Account> GetAccountBySnam(string snam)
        {
            return await WithConnection(async conn =>
                await conn.QueryFirstOrDefaultAsync<Account>(_dataContext.GetAccountBySnam, new { Snam = snam }));
        }

        public Task<int> UpdateAccountNameBySnam(string newAccountName, string snam, string changedBy, string expectedAccountName = null) =>
            Rename(_dataContext.UpdateAccountNameBySnam, new { NewAccountName = newAccountName, Snam = snam, ExpectedAccountName = expectedAccountName }, changedBy);

        public Task<int> UpdateAccountNameById(string newAccountName, int accountId, string changedBy, string expectedAccountName = null) =>
            Rename(_dataContext.UpdateAccountNameById, new { NewAccountName = newAccountName, AccountID = accountId, ExpectedAccountName = expectedAccountName }, changedBy);

        // Runs an UPDATE that outputs each renamed row, and records them in the audit trail.
        private async Task<int> Rename(string sql, object parameters, string changedBy)
        {
            return await InTransaction(async (conn, tx) =>
            {
                var changes = (await conn.QueryAsync<AccountChange>(sql, parameters, tx)).ToList();
                await AddChanges(conn, tx, changedBy, AccountChange.Renamed, changes);
                return changes.Count;
            });
        }

        public async Task<Account> CreateAccount(string accountName, string snam, string changedBy)
        {
            return await InTransaction(async (conn, tx) =>
            {
                Account account;
                try
                {
                    account = await conn.QuerySingleAsync<Account>(_dataContext.CreateAccount,
                        new { AccountName = accountName, Snam = snam }, tx);
                }
                // 2627: unique constraint violated; 2601: unique index violated. Thrown from in here,
                // because WithConnection wraps any SqlException that leaves it.
                catch (SqlException ex) when (ex.Number is 2627 or 2601)
                {
                    throw new DuplicateSnamException(snam, ex);
                }
                await AddChanges(conn, tx, changedBy, AccountChange.Created, new[]
                {
                    new AccountChange { AccountID = account.AccountID, Snam = account.Snam, NewAccountName = account.AccountName },
                });
                return account;
            });
        }

        public Task<int> DeleteAccountBySnam(string snam, string changedBy, string expectedAccountName = null) =>
            Delete(_dataContext.DeleteAccountBySnam, new { Snam = snam, ExpectedAccountName = expectedAccountName }, changedBy);

        public Task<int> DeleteAccountById(int accountId, string changedBy, string expectedAccountName = null) =>
            Delete(_dataContext.DeleteAccountById, new { AccountID = accountId, ExpectedAccountName = expectedAccountName }, changedBy);

        // Runs a DELETE that outputs each deleted row, and records them in the audit trail.
        private async Task<int> Delete(string sql, object parameters, string changedBy)
        {
            return await InTransaction(async (conn, tx) =>
            {
                var deleted = (await conn.QueryAsync<Account>(sql, parameters, tx)).ToList();
                await AddChanges(conn, tx, changedBy, AccountChange.Deleted,
                    deleted.Select(a => new AccountChange { AccountID = a.AccountID, Snam = a.Snam, OldAccountName = a.AccountName }));
                return deleted.Count;
            });
        }

        public async Task<IEnumerable<AccountChange>> GetAccountChanges(string snam, int limit)
        {
            return await WithConnection(async conn =>
                await conn.QueryAsync<AccountChange>(_dataContext.GetAccountChanges, new { Snam = snam, Limit = limit }));
        }

        private Task AddChanges(IDbConnection conn, IDbTransaction tx, string changedBy, string action, IEnumerable<AccountChange> changes)
        {
            var rows = changes.Select(c => new
            {
                ChangedBy = changedBy,
                Action = action,
                c.AccountID,
                c.Snam,
                c.OldAccountName,
                c.NewAccountName,
            }).ToList();
            // Dapper runs the INSERT once per row.
            return rows.Count == 0 ? Task.CompletedTask : conn.ExecuteAsync(_dataContext.AddAccountChange, rows, tx);
        }

        // Runs the work in a transaction that's committed only if it all succeeds, so a change
        // is never saved without its audit row (for example when the AccountChanges table is missing).
        private Task<T> InTransaction<T>(System.Func<IDbConnection, IDbTransaction, Task<T>> work)
        {
            return WithConnection(async conn =>
            {
                using var tx = conn.BeginTransaction();
                var result = await work(conn, tx);
                tx.Commit();
                return result;
            });
        }
    }
}
