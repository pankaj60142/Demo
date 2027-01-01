using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Demo.Services.Queries
{
    // All the SQL the API runs, in one place. Values are always passed as parameters, never put into the text,
    // so a request can't inject SQL.
    public class DataContext : IDataContext
    {
        public string GetAllAccounts => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS]";

        // Two results: how many accounts match, then one page of them in AccountID order. @Search null matches
        // every account; otherwise an account matches when its name or Snam contains @Pattern's text (a LIKE
        // pattern with \ as the escape character), or its AccountID is @Search.
        private const string Matches = "@Search IS NULL OR [AccountName] LIKE @Pattern ESCAPE '\\' OR [Snam] LIKE @Pattern ESCAPE '\\' OR CONVERT(varchar(11), [AccountID]) = @Search";
        public string FindAccounts =>
            "SELECT COUNT(*) FROM [dbo].[ACCOUNTS] WHERE " + Matches + ";" +
            "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] WHERE " + Matches +
            " ORDER BY [AccountID] OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY";

        public string GetAccount => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] Where AccountID LIKE @SearchInput  OR AccountName Like @SearchInput   OR Snam Like @SearchInput";

        public string GetAccountById => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] WHERE [AccountID] = @AccountID";

        public string GetAccountBySnam => "SELECT [AccountID], [AccountName], [Snam] FROM [dbo].[ACCOUNTS] WHERE [Snam] = @Snam";

        // Returns the new row, including the AccountID SQL Server gave it.
        public string CreateAccount => "INSERT INTO [dbo].[ACCOUNTS] ([AccountName], [Snam]) OUTPUT INSERTED.[AccountID], INSERTED.[AccountName], INSERTED.[Snam] VALUES (@AccountName, @Snam)";

        // Only when the account still has @ExpectedAccountName, if that's given (for If-Match). The name is compared
        // exactly: the binary collation makes case count, and the added '|' makes trailing spaces count.
        private const string StillNamed = " AND (@ExpectedAccountName IS NULL OR [AccountName] + N'|' = @ExpectedAccountName + N'|' COLLATE Latin1_General_BIN2)";

        // Returns the deleted rows, for the audit trail.
        public string DeleteAccountBySnam => "DELETE FROM [dbo].[ACCOUNTS] OUTPUT DELETED.[AccountID], DELETED.[AccountName], DELETED.[Snam] WHERE [Snam] = @Snam" + StillNamed;

        // Returns each changed row with its old and new name, for the audit trail.
        public string UpdateAccountNameBySnam => "UPDATE [dbo].[ACCOUNTS] SET [AccountName] = @NewAccountName OUTPUT INSERTED.[AccountID], INSERTED.[Snam], DELETED.[AccountName] AS [OldAccountName], INSERTED.[AccountName] AS [NewAccountName] WHERE [Snam] = @Snam" + StillNamed;

        public string DeleteAccountById => "DELETE FROM [dbo].[ACCOUNTS] OUTPUT DELETED.[AccountID], DELETED.[AccountName], DELETED.[Snam] WHERE [AccountID] = @AccountID" + StillNamed;

        public string UpdateAccountNameById => "UPDATE [dbo].[ACCOUNTS] SET [AccountName] = @NewAccountName OUTPUT INSERTED.[AccountID], INSERTED.[Snam], DELETED.[AccountName] AS [OldAccountName], INSERTED.[AccountName] AS [NewAccountName] WHERE [AccountID] = @AccountID" + StillNamed;

        public string AddAccountChange => "INSERT INTO [dbo].[AccountChanges] ([ChangedAt], [ChangedBy], [Action], [AccountID], [Snam], [OldAccountName], [NewAccountName]) VALUES (SYSUTCDATETIME(), @ChangedBy, @Action, @AccountID, @Snam, @OldAccountName, @NewAccountName)";

        // Newest first. @Snam null means every account.
        public string GetAccountChanges => "SELECT TOP (@Limit) [Id], [ChangedAt], [ChangedBy], [Action], [AccountID], [Snam], [OldAccountName], [NewAccountName] FROM [dbo].[AccountChanges] WHERE @Snam IS NULL OR [Snam] = @Snam ORDER BY [Id] DESC";
    }
}
