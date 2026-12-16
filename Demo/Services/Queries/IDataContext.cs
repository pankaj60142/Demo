using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Queries
{
    public interface IDataContext
    {
        string GetAllAccounts { get; }
        string FindAccounts { get; }
        string GetAccount { get; }
        string GetAccountById { get; }
        string GetAccountBySnam { get; }
        string CreateAccount { get; }
        string DeleteAccountBySnam { get; }
        string UpdateAccountNameBySnam { get; }
        string DeleteAccountById { get; }
        string UpdateAccountNameById { get; }
        string AddAccountChange { get; }
        string GetAccountChanges { get; }
    }
}
