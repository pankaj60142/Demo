using Microsoft.Data.SqlClient;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Demo.Tests
{
    // Talks to the SQL Server named by the DEMO_TEST_SQL_SERVER environment variable,
    // for example "Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True;".
    // Without it, the SQL Server tests are skipped.
    public static class SqlServerDatabase
    {
        public const string EnvironmentVariable = "DEMO_TEST_SQL_SERVER";

        public static string ServerConnectionString => Environment.GetEnvironmentVariable(EnvironmentVariable);

        public static bool IsConfigured => !string.IsNullOrWhiteSpace(ServerConnectionString);

        public static string ConnectionString(string database) =>
            new SqlConnectionStringBuilder(ServerConnectionString) { InitialCatalog = database }.ConnectionString + ";";

        // Drops the Demo database and runs "Demo DB Script.sql" to create it again.
        public static void Recreate()
        {
            SqlConnection.ClearAllPools();
            Execute("master", """
                IF DB_ID(N'Demo') IS NOT NULL
                BEGIN
                    ALTER DATABASE [Demo] SET SINGLE_USER WITH ROLLBACK IMMEDIATE
                    DROP DATABASE [Demo]
                END
                """);

            // Run every batch on one connection, like sqlcmd, so the script's USE statements carry over.
            var script = File.ReadAllText(FindScript());
            using var connection = new SqlConnection(ConnectionString("master"));
            connection.Open();
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                                       .Where(b => !string.IsNullOrWhiteSpace(b)))
            {
                using var command = new SqlCommand(batch, connection);
                command.ExecuteNonQuery();
            }
        }

        public static void Execute(string database, string sql)
        {
            using var connection = new SqlConnection(ConnectionString(database));
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        public static T Scalar<T>(string sql)
        {
            using var connection = new SqlConnection(ConnectionString("Demo"));
            connection.Open();
            using var command = new SqlCommand(sql, connection);
            var value = command.ExecuteScalar();
            return value is null or DBNull ? default : (T)value;
        }

        private static string FindScript()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var path = Path.Combine(dir.FullName, "Demo DB Script.sql");
                if (File.Exists(path))
                {
                    return path;
                }
            }
            throw new FileNotFoundException("Could not find 'Demo DB Script.sql' above " + AppContext.BaseDirectory);
        }
    }
}
