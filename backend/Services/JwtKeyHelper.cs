using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace ERP.Warehouse.Api.Services;

public static class JwtKeyHelper
{
    public static string ResolveSigningKey(IConfiguration configuration)
    {
        var key = configuration["Jwt:SigningKey"]
            ?? configuration["Jwt:Secret"]
            ?? Environment.GetEnvironmentVariable("JWT_SECRET");

        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey (or JWT_SECRET) is missing or shorter than 32 bytes. Configure a strong signing key in environment variables or configuration.");
        }

        return key;
    }

    public static SymmetricSecurityKey CreateSymmetricKey(IConfiguration configuration)
    {
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ResolveSigningKey(configuration)));
    }
}
