using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace ERP.Warehouse.IntegrationTests.Infrastructure;

/// <summary>
/// A company of its own for one test: registered through the public sign-up endpoint and signed in
/// through /api/auth/login, so every request carries a real JWT. Each test gets its own company, so tests
/// never see each other's data.
/// </summary>
public sealed class TenantSession : IDisposable
{
    private readonly ErpApiFixture _fixture;

    private TenantSession(ErpApiFixture fixture, HttpClient client, Guid tenantId, Guid warehouseId)
    {
        _fixture = fixture;
        Client = client;
        TenantId = tenantId;
        WarehouseId = warehouseId;
    }

    public HttpClient Client { get; }
    public Guid TenantId { get; }
    public Guid WarehouseId { get; }

    public static async Task<TenantSession> CreateAsync(ErpApiFixture fixture)
    {
        var slug = $"it-{Guid.NewGuid():N}"[..14];
        // A throwaway password made for this run only; it is never written anywhere.
        var password = "It" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('/', 'x').Replace('+', 'y') + "7a!";
        var client = fixture.Factory.CreateClient();

        var register = await client.PostAsJsonAsync("/api/v1/public/tenants/register", new
        {
            companyName = $"Integration {slug}",
            slug,
            adminFullName = "Integration Admin",
            adminUsername = "admin",
            adminPassword = password,
            contactInfo = $"{slug}@example.test",
            plan = "Pro"
        });
        var registered = await HttpAssert.ReadAsync(register, HttpStatusCode.Created);
        var tenantId = registered.GetProperty("tenant").GetProperty("id").GetGuid();

        // Sign-up asks the owner to confirm the e-mail address before signing in. The test database has
        // no mailbox, so the confirmation is recorded directly in this run's own database.
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var confirm = new NpgsqlCommand(
                "UPDATE users SET email_confirmed = TRUE WHERE tenant_id = @tenant", connection);
            confirm.Parameters.AddWithValue("tenant", tenantId);
            Assert.Equal(1, await confirm.ExecuteNonQueryAsync());
        }

        var login = await client.PostAsJsonAsync("/api/auth/login", new { username = $"admin@{slug}", password });
        var session = await HttpAssert.ReadAsync(login, HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());

        var warehouses = await HttpAssert.ReadAsync(await client.GetAsync("/api/warehouses"), HttpStatusCode.OK);
        var warehouseId = warehouses.EnumerateArray().Single().GetProperty("id").GetGuid();

        return new TenantSession(fixture, client, tenantId, warehouseId);
    }

    public async Task OpenShiftAsync()
    {
        var response = await Client.PostAsJsonAsync("/api/pos/shifts/open",
            new { cashierName = "Integration Admin", terminalId = "IT-1", openingFloat = 0m });
        await HttpAssert.ReadAsync(response, HttpStatusCode.OK);
    }

    public async Task<Guid> CreateProductAsync(string sku, decimal costPrice, decimal sellingPrice)
    {
        var response = await Client.PostAsJsonAsync("/api/products", new
        {
            name = $"Product {sku}",
            sku,
            costPrice,
            sellingPrice,
            minSellingPrice = 0m,
            unit = "Piece"
        });
        return (await HttpAssert.ReadAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    public async Task AddStockAsync(Guid productId, int quantity)
    {
        var response = await Client.PostAsJsonAsync("/api/inventory/adjustments", new
        {
            productId,
            warehouseId = WarehouseId,
            adjustmentType = "SURPLUS",
            quantity,
            reason = "integration test opening stock"
        });
        await HttpAssert.ReadAsync(response, HttpStatusCode.OK);
    }

    public Task<HttpResponseMessage> SellCashAsync(Guid productId, int quantity) =>
        Client.PostAsJsonAsync("/api/pos/invoices", new
        {
            warehouseId = WarehouseId,
            paymentMethod = "CASH",
            items = new[] { new { productId, quantity } }
        });

    public Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters) =>
        Db.ScalarAsync<T>(_fixture.ConnectionString, sql, parameters);

    public Task<decimal> StockAsync(Guid productId) =>
        ScalarAsync<decimal>(
            "SELECT quantity FROM warehouse_stock WHERE product_id = @product AND warehouse_id = @warehouse",
            ("product", productId), ("warehouse", WarehouseId));

    public void Dispose() => Client.Dispose();
}

public static class HttpAssert
{
    /// <summary>Asserts the status code (showing the body when it differs) and returns the JSON body.</summary>
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery}: expected {(int)expected}, got {(int)response.StatusCode}. Body: {body}");
        return string.IsNullOrEmpty(body) ? default : JsonDocument.Parse(body).RootElement.Clone();
    }

    public static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(body))
        {
            return null;
        }
        var root = JsonDocument.Parse(body).RootElement;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errorCode", out var code) ? code.GetString() : null;
    }
}

public static class Db
{
    public static async Task<T> ScalarAsync<T>(string connectionString, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        var result = await command.ExecuteScalarAsync();
        Assert.False(result is null or DBNull, $"Query returned no value: {sql}");
        return (T)Convert.ChangeType(result!, typeof(T));
    }
}
