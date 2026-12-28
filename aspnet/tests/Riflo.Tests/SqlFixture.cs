using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Riflo.Tests;

/// <summary>Runs only when RIFLO_TEST_SQL holds a SQL Server connection string (a login that can create databases).</summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute() { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RIFLO_TEST_SQL"))) Skip = "Set RIFLO_TEST_SQL to run the SQL Server integration tests."; }
}

/// <summary>
/// A fresh database built from db/01_schema.sql and db/02_seed.sql — each file sent as ONE batch (they have no GO),
/// twice, to prove they run as-is and are safe to re-run — and the web app on top of it.
/// </summary>
public sealed class SqlFixture : IDisposable
{
    public string? Connection { get; }
    public WebApplicationFactory<Program>? Factory { get; }
    private readonly string? _server;
    private readonly string _db = "RifloTest_" + Guid.NewGuid().ToString("N")[..8];

    public SqlFixture()
    {
        _server = Environment.GetEnvironmentVariable("RIFLO_TEST_SQL");
        if (string.IsNullOrEmpty(_server)) return;
        using (var c = new SqlConnection(_server))
        {
            c.Open();
            new SqlCommand($"CREATE DATABASE [{_db}] COLLATE Arabic_100_CI_AS", c).ExecuteNonQuery();
        }
        Connection = new SqlConnectionStringBuilder(_server) { InitialCatalog = _db }.ConnectionString;
        foreach (var file in new[] { "01_schema.sql", "02_seed.sql", "01_schema.sql", "02_seed.sql" }) RunScript(file);
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            // UseSetting reaches the configuration before Program reads the connection string.
            b.UseSetting("ConnectionStrings:Riflo", Connection);
        });
    }

    public void RunScript(string file)
    {
        var sql = File.ReadAllText(Path.Combine(TestData.Root, "db", file));
        Assert.DoesNotMatch(new Regex(@"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase), sql);
        using var c = new SqlConnection(Connection);
        c.Open();
        using var cmd = new SqlCommand(sql, c) { CommandTimeout = 120 };
        cmd.ExecuteNonQuery();
    }

    public object? Scalar(string sql, params (string, object)[] args)
    {
        using var c = new SqlConnection(Connection);
        c.Open();
        using var cmd = new SqlCommand(sql, c);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        return cmd.ExecuteScalar();
    }

    public void Dispose()
    {
        Factory?.Dispose();
        if (string.IsNullOrEmpty(_server)) return;
        SqlConnection.ClearAllPools();
        using var c = new SqlConnection(_server);
        c.Open();
        new SqlCommand($"ALTER DATABASE [{_db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_db}]", c).ExecuteNonQuery();
    }
}

[CollectionDefinition("sql")]
public class SqlCollection : ICollectionFixture<SqlFixture> { }
