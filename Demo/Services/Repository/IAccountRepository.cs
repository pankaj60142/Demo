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
        Task UpdateAccountNameBySnam(string newAccountName, string snam);
    }
}
