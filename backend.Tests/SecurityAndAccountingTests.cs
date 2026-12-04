using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ERP.Warehouse.Api.Services;
using Xunit;

namespace ERP.Warehouse.Tests;

public class SecurityAndAccountingTests
{
    [Fact]
    public void PasswordHasher_HashesWithPbkdf2_AndRejectsPlaintext()
    {
        var hash = PasswordHasher.Hash("ahmed2026");

        Assert.StartsWith("AQAAAA", hash);
        Assert.False(PasswordHasher.NeedsRehash(hash));
        Assert.True(PasswordHasher.Verify("ahmed2026", hash));
        Assert.False(PasswordHasher.Verify("wrong", hash));
        // Plaintext stored password must never match
        Assert.False(PasswordHasher.Verify("123", "123"));
    }

    [Fact]
    public void JwtKeyHelper_ThrowsWhenMissingOrShort_AndSucceedsWhenStrong()
    {
        var emptyConfig = new ConfigurationBuilder().Build();
        Environment.SetEnvironmentVariable("JWT_SECRET", null);
        Assert.Throws<InvalidOperationException>(() => JwtKeyHelper.ResolveSigningKey(emptyConfig));

        var shortConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = "short-key" })
            .Build();
        Assert.Throws<InvalidOperationException>(() => JwtKeyHelper.ResolveSigningKey(shortConfig));

        var validConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = "TestSigningKey_AtLeast32BytesLong_2026!!"
            })
            .Build();
        var key = JwtKeyHelper.CreateSymmetricKey(validConfig);
        Assert.True(key.KeySize >= 256);
    }

    [Fact]
    public void TenantProvider_IgnoresSpoofedHeaders_UsesJwtClaimsOnly()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString();
        httpContext.Request.Headers["X-Tenant-Slug"] = "m";
        httpContext.Request.Headers["X-Platform-SuperAdmin"] = "true";

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var provider = new TenantProvider(accessor);

        Assert.Null(provider.CurrentTenantId);
        Assert.Null(provider.CurrentTenantSlug);
        Assert.False(provider.IsPlatformSuperAdmin);

        var realTenantId = Guid.NewGuid();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("tenant_id", realTenantId.ToString()),
            new Claim("tenant_slug", "baghdad-store"),
            new Claim(ClaimTypes.Role, "SuperAdmin")
        }, "Bearer"));

        Assert.Equal(realTenantId, provider.CurrentTenantId);
        Assert.Equal("baghdad-store", provider.CurrentTenantSlug);
        Assert.False(provider.IsPlatformSuperAdmin);
    }

    [Fact]
    public void AccountValidationHelper_AcceptsIraqiMarketUsernamesAndPracticalPasswords()
    {
        var (okPhone, _) = AccountValidationHelper.ValidateUsername("07701234567");
        var (okArabic, _) = AccountValidationHelper.ValidateUsername("أحمد_العراق");
        var (okPw, _, _) = AccountValidationHelper.ValidatePassword("123456", 6);
        var (shortPw, errCode, minLen) = AccountValidationHelper.ValidatePassword("12345", 6);

        Assert.True(okPhone);
        Assert.True(okArabic);
        Assert.True(okPw);
        Assert.False(shortPw);
        Assert.Equal("ERR_PASSWORD_TOO_SHORT", errCode);
        Assert.Equal(6, minLen);
    }
}
