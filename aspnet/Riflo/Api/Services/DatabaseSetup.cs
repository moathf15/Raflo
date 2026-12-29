using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace Riflo.Api.Services;

/// <summary>
/// First run on a new machine: creates the database named in DefaultConnection if it is missing, then runs
/// sql/create-database.sql (built into the app) when the tables are missing or older than this version.
/// The script is one batch with no GO and is safe to run again, so nothing that exists is lost.
/// Turn off with Database:AutoSetup = false (for example when the login may not create databases).
/// </summary>
public static class DatabaseSetup
{
    public static async Task EnsureAsync(string connectionString, ILogger logger)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var name = target.InitialCatalog;
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("DefaultConnection must name a database, e.g. Database=Riflo.");

        // 1) the database itself
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var c = new SqlConnection(master.ConnectionString))
        {
            await c.OpenAsync();
            await using var exists = new SqlCommand("SELECT DB_ID(@n)", c);
            exists.Parameters.AddWithValue("@n", name);
            if (await exists.ExecuteScalarAsync() is null or DBNull)
            {
                if (!Regex.IsMatch(name, @"^[A-Za-z0-9_\-]{1,100}$"))
                    throw new InvalidOperationException("Create the database by hand: its name has unusual characters.");
                logger.LogWarning("Database {Name} not found: creating it.", name);
                await using var create = new SqlCommand($"CREATE DATABASE [{name}] COLLATE Arabic_100_CI_AS", c) { CommandTimeout = 120 };
                await create.ExecuteNonQueryAsync();
            }
        }

        // 2) the tables and the Madinah places
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync();
        await using (var check = new SqlCommand(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.Users', N'U') IS NULL OR COL_LENGTH(N'dbo.Users', N'SecurityStamp') IS NULL " +
            "OR OBJECT_ID(N'dbo.TripCreationCodes', N'U') IS NULL OR OBJECT_ID(N'dbo.BoardingChecks', N'U') IS NULL OR COL_LENGTH(N'dbo.Agencies', N'TripAllowance') IS NULL OR OBJECT_ID(N'dbo.GuestTokens', N'U') IS NULL OR NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'Places') THEN 1 ELSE 0 END", db))
        {
            if ((int)(await check.ExecuteScalarAsync())! == 0) return;
        }
        logger.LogWarning("Tables missing in {Name}: running sql/create-database.sql.", name);
        await using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Riflo.sql.create-database.sql")
            ?? throw new InvalidOperationException("sql/create-database.sql is not built into the app.");
        using var reader = new StreamReader(stream);
        var script = await reader.ReadToEndAsync();
        await using var run = new SqlCommand(script, db) { CommandTimeout = 600 };
        await run.ExecuteNonQueryAsync();
        logger.LogInformation("Database {Name} is ready.", name);
    }
}
