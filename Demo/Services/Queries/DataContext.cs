using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Queries
{
    public class DataContext : IDataContext
    {
        public string GetAllAccounts => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS]";

        public string GetAccount => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] Where AccountID LIKE @SearchInput  OR AccountName Like @SearchInput   OR Snam Like @SearchInput";

        public string GetAccountById => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] WHERE [AccountID] = @AccountID";

        public string GetAccountBySnam => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] WHERE [Snam] = @Snam";

        // Returns the new row, including the AccountID SQL Server gave it.
        public string CreateAccount => "INSERT INTO [dbo].[ACCOUNTS] ([AccountName], [Snam]) OUTPUT INSERTED.[AccountID], INSERTED.[AccountName], INSERTED.[Snam] VALUES (@AccountName, @Snam)";

        public string DeleteAccountBySnam => "DELETE FROM [dbo].[ACCOUNTS] WHERE [Snam] = @Snam";

        public string UpdateAccountNameBySnam => "UPDATE [ACCOUNTS] SET [AccountName] = @NewAccountName WHERE [Snam] = @Snam";
    }
}
