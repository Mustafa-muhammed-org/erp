using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

// One API host and one database are shared by every test, so tests run one after another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ERP.Warehouse.IntegrationTests.Infrastructure;

/// <summary>
/// Starts the real API in-process against a new, empty PostgreSQL database. The schema is built by the
/// same embedded scripts the API applies at startup (Data/SchemaScriptRunner.cs). The database is
/// dropped when the test run ends.
///
/// The server comes from ERP_TEST_POSTGRES: an Npgsql connection string for a role that may create and
/// drop databases, for example "Host=localhost;Username=postgres" (a password, if the server needs one,
/// can come from PGPASSWORD). Without it the run fails; integration tests are never skipped silently.
/// </summary>
public sealed class ErpApiFixture : IAsyncLifetime
{
    public const string ServerVariable = "ERP_TEST_POSTGRES";

    private static readonly string[] OverriddenVariables = { "DATABASE_URL", "JWT_SECRET", "REDIS_URL" };
    private readonly Dictionary<string, string?> _previousValues = new();
    private string _adminConnectionString = string.Empty;

    public string DatabaseName { get; } = $"erp_it_{Guid.NewGuid():N}";
    public string ConnectionString { get; private set; } = string.Empty;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable(ServerVariable);
        if (string.IsNullOrWhiteSpace(server))
        {
            throw new InvalidOperationException(
                $"{ServerVariable} is not set. Integration tests need a PostgreSQL server: set it to an Npgsql " +
                "connection string for a role that can create databases, e.g. \"Host=localhost;Username=postgres\" (password from PGPASSWORD if needed).");
        }

        var admin = new NpgsqlConnectionStringBuilder(server) { Database = "postgres", Pooling = false };
        _adminConnectionString = admin.ConnectionString;
        await using (var connection = new NpgsqlConnection(_adminConnectionString))
        {
            await connection.OpenAsync();
            // The name is generated above from a GUID, never from input, so it is safe as an identifier.
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{DatabaseName}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = DatabaseName }.ConnectionString;

        // Program.cs reads these from the environment while it builds the host.
        foreach (var name in OverriddenVariables)
        {
            _previousValues[name] = Environment.GetEnvironmentVariable(name);
        }
        Environment.SetEnvironmentVariable("DATABASE_URL", ConnectionString);
        Environment.SetEnvironmentVariable("JWT_SECRET", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
        // No Redis in tests: an unreachable address makes the API run without it, as it does in production when Redis is absent.
        Environment.SetEnvironmentVariable("REDIS_URL", "127.0.0.1:1,abortConnect=true,connectTimeout=200");

        Factory = new WebApplicationFactory<Program>();
        // Creating the server runs startup: schema scripts are applied here, and a failure stops the run.
        _ = Factory.Server;
    }

    public async Task DisposeAsync()
    {
        if (Factory != null)
        {
            await Factory.DisposeAsync();
        }

        foreach (var (name, value) in _previousValues)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        if (string.IsNullOrEmpty(_adminConnectionString))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ErpApiFixture>
{
    public const string Name = "api";
}
