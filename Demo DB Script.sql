USE [master]
GO
/****** Object:  Database [Demo]    Script Date: 10/17/2023 4:18:36 PM ******/
-- The data and log files go in the SQL Server instance's default data folder.
CREATE DATABASE [Demo]
GO
ALTER DATABASE [Demo] SET COMPATIBILITY_LEVEL = 150
GO
IF (1 = FULLTEXTSERVICEPROPERTY('IsFullTextInstalled'))
begin
EXEC [Demo].[dbo].[sp_fulltext_database] @action = 'enable'
end
GO
ALTER DATABASE [Demo] SET ANSI_NULL_DEFAULT OFF 
GO
ALTER DATABASE [Demo] SET ANSI_NULLS OFF 
GO
ALTER DATABASE [Demo] SET ANSI_PADDING OFF 
GO
ALTER DATABASE [Demo] SET ANSI_WARNINGS OFF 
GO
ALTER DATABASE [Demo] SET ARITHABORT OFF 
GO
ALTER DATABASE [Demo] SET AUTO_CLOSE OFF 
GO
ALTER DATABASE [Demo] SET AUTO_SHRINK OFF 
GO
ALTER DATABASE [Demo] SET AUTO_UPDATE_STATISTICS ON 
GO
ALTER DATABASE [Demo] SET CURSOR_CLOSE_ON_COMMIT OFF 
GO
ALTER DATABASE [Demo] SET CURSOR_DEFAULT  GLOBAL 
GO
ALTER DATABASE [Demo] SET CONCAT_NULL_YIELDS_NULL OFF 
GO
ALTER DATABASE [Demo] SET NUMERIC_ROUNDABORT OFF 
GO
ALTER DATABASE [Demo] SET QUOTED_IDENTIFIER OFF 
GO
ALTER DATABASE [Demo] SET RECURSIVE_TRIGGERS OFF 
GO
ALTER DATABASE [Demo] SET  DISABLE_BROKER 
GO
ALTER DATABASE [Demo] SET AUTO_UPDATE_STATISTICS_ASYNC OFF 
GO
ALTER DATABASE [Demo] SET DATE_CORRELATION_OPTIMIZATION OFF 
GO
ALTER DATABASE [Demo] SET TRUSTWORTHY OFF 
GO
ALTER DATABASE [Demo] SET ALLOW_SNAPSHOT_ISOLATION OFF 
GO
ALTER DATABASE [Demo] SET PARAMETERIZATION SIMPLE 
GO
ALTER DATABASE [Demo] SET READ_COMMITTED_SNAPSHOT OFF 
GO
ALTER DATABASE [Demo] SET HONOR_BROKER_PRIORITY OFF 
GO
ALTER DATABASE [Demo] SET RECOVERY SIMPLE 
GO
ALTER DATABASE [Demo] SET  MULTI_USER 
GO
ALTER DATABASE [Demo] SET PAGE_VERIFY CHECKSUM  
GO
ALTER DATABASE [Demo] SET DB_CHAINING OFF 
GO
ALTER DATABASE [Demo] SET FILESTREAM( NON_TRANSACTED_ACCESS = OFF ) 
GO
ALTER DATABASE [Demo] SET TARGET_RECOVERY_TIME = 60 SECONDS 
GO
ALTER DATABASE [Demo] SET DELAYED_DURABILITY = DISABLED 
GO
ALTER DATABASE [Demo] SET ACCELERATED_DATABASE_RECOVERY = OFF  
GO
ALTER DATABASE [Demo] SET QUERY_STORE = OFF
GO
USE [Demo]
GO
/****** Object:  User [DemoUser] ******/
-- Optional: only created when a SQL Server login named DemoUser already exists.
IF SUSER_ID(N'DemoUser') IS NOT NULL
BEGIN
    CREATE USER [DemoUser] FOR LOGIN [DemoUser] WITH DEFAULT_SCHEMA=[dbo]
    ALTER ROLE [db_owner] ADD MEMBER [DemoUser]
END
GO
/****** Object:  Table [dbo].[ACCOUNTS]    Script Date: 10/17/2023 4:18:36 PM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ACCOUNTS](
	[AccountID] [int] IDENTITY(1,1) NOT NULL,
	[AccountName] [varchar](240) NULL,
	[Snam] [varchar](50) NULL,
PRIMARY KEY CLUSTERED 
(
	[AccountID] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
-- The API finds, renames and deletes accounts by Snam, so no two accounts may share one.
-- The comparison follows the column's collation, which ignores case: TST001 and tst001 clash.
CONSTRAINT [UQ_ACCOUNTS_Snam] UNIQUE NONCLUSTERED ([Snam])
) ON [PRIMARY]
GO
/****** Sample data (only added to an empty table) ******/
IF NOT EXISTS (SELECT 1 FROM [dbo].[ACCOUNTS])
BEGIN
    INSERT INTO [dbo].[ACCOUNTS] ([AccountName], [Snam]) VALUES ('Happy', 'TST001')
    INSERT INTO [dbo].[ACCOUNTS] ([AccountName], [Snam]) VALUES ('Lucky', 'TST002')
    INSERT INTO [dbo].[ACCOUNTS] ([AccountName], [Snam]) VALUES ('Good',  'TST003')
END
GO
/****** Object:  Table [dbo].[AccountChanges] ******/
-- The audit trail: one row for each account the API creates, renames or deletes.
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AccountChanges](
	[Id] [int] IDENTITY(1,1) NOT NULL PRIMARY KEY,
	[ChangedAt] [datetime2](3) NOT NULL,      -- UTC
	[ChangedBy] [varchar](100) NOT NULL,      -- the name of the API key that made the change
	[Action] [varchar](10) NOT NULL,          -- Created, Renamed or Deleted
	[AccountID] [int] NOT NULL,
	[Snam] [varchar](50) NULL,
	[OldAccountName] [varchar](240) NULL,     -- NULL when Created
	[NewAccountName] [varchar](240) NULL      -- NULL when Deleted
)
GO
CREATE NONCLUSTERED INDEX [IX_AccountChanges_Snam] ON [dbo].[AccountChanges] ([Snam], [Id])
GO
/****** Object:  Table [dbo].[Log]    Script Date: 10/17/2023 4:18:36 PM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Log](
	[Id] [int] IDENTITY(1,1) NOT NULL,
	[Date] [datetime] NOT NULL,
	[Thread] [varchar](255) NOT NULL,
	[Level] [varchar](50) NOT NULL,
	[Logger] [varchar](255) NOT NULL,
	[Message] [varchar](4000) NOT NULL,
	[Exception] [varchar](2000) NULL
) ON [PRIMARY]
GO
USE [master]
GO
ALTER DATABASE [Demo] SET  READ_WRITE 
GO
