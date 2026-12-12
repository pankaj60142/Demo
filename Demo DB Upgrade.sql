-- Brings an existing Demo database up to date with "Demo DB Script.sql".
-- Safe to run more than once: each step checks whether it's already done.
-- (A new database made with "Demo DB Script.sql" is already up to date.)
--
--   sqlcmd -S localhost\SQLEXPRESS -E -C -b -i "Demo DB Upgrade.sql"
USE [Demo]
GO
SET NOCOUNT ON
GO
-- Step 1: Snam must be unique (constraint UQ_ACCOUNTS_Snam).
-- If some accounts share a Snam (ignoring case), this lists them and stops without changing
-- anything. Give each of them its own Snam, or delete the extra ones, and run the script again.
IF OBJECT_ID(N'[dbo].[UQ_ACCOUNTS_Snam]', N'UQ') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM [dbo].[ACCOUNTS] GROUP BY [Snam] HAVING COUNT(*) > 1)
    BEGIN
        SELECT [AccountID], [AccountName], [Snam]
        FROM (SELECT *, COUNT(*) OVER (PARTITION BY [Snam]) AS [Shared] FROM [dbo].[ACCOUNTS]) AS a
        WHERE [Shared] > 1
        ORDER BY [Snam], [AccountID];

        RAISERROR(N'These accounts share a Snam, so it can''t be made unique. Give each its own Snam (or delete the extras) and run this script again.', 16, 1);
        RETURN;
    END

    ALTER TABLE [dbo].[ACCOUNTS] ADD CONSTRAINT [UQ_ACCOUNTS_Snam] UNIQUE NONCLUSTERED ([Snam]);
    PRINT N'Added the unique constraint on ACCOUNTS.Snam.';
END
ELSE
    PRINT N'ACCOUNTS.Snam is already unique.';
GO
-- Step 2: the audit trail table (AccountChanges). The API can't create, rename or delete
-- accounts without it, and /health reports Unhealthy until it exists.
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF OBJECT_ID(N'[dbo].[AccountChanges]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AccountChanges](
    	[Id] [int] IDENTITY(1,1) NOT NULL PRIMARY KEY,
    	[ChangedAt] [datetime2](3) NOT NULL,      -- UTC
    	[ChangedBy] [varchar](100) NOT NULL,      -- the name of the API key that made the change
    	[Action] [varchar](10) NOT NULL,          -- Created, Renamed or Deleted
    	[AccountID] [int] NOT NULL,
    	[Snam] [varchar](50) NULL,
    	[OldAccountName] [varchar](240) NULL,     -- NULL when Created
    	[NewAccountName] [varchar](240) NULL      -- NULL when Deleted
    );
    CREATE NONCLUSTERED INDEX [IX_AccountChanges_Snam] ON [dbo].[AccountChanges] ([Snam], [Id]);
    PRINT N'Added the AccountChanges table (audit trail).';
END
ELSE
    PRINT N'The AccountChanges table already exists.';
GO
