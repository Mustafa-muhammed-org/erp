using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public record WebPushResult(bool Success, string? ErrorDetail = null);

public interface IWebPushService
{
    bool IsConfigured { get; }
    string? PublicKey { get; }
    Task<WebPushResult> SendAsync(LoyaltyPushSubscription subscription, string title, string body, string url, CancellationToken ct = default);
}

/// <summary>
/// Pure-.NET 8 RFC 8291 (aes128gcm) + RFC 8292 (VAPID ES256) Web Push sender with zero external dependencies.
/// </summary>
public sealed class WebPushService : IWebPushService
{
    private readonly HttpClient _http;
    private readonly ILogger<WebPushService> _logger;
    private readonly string? _publicKey;
    private readonly string? _privateKey;
    private readonly string _subject;

    public WebPushService(HttpClient http, IConfiguration config, ILogger<WebPushService> logger)
    {
        _http = http;
        _logger = logger;
        _publicKey = Environment.GetEnvironmentVariable("VAPID_PUBLIC_KEY") ?? config["Vapid:PublicKey"];
        _privateKey = Environment.GetEnvironmentVariable("VAPID_PRIVATE_KEY") ?? config["Vapid:PrivateKey"];
        _subject = Environment.GetEnvironmentVariable("VAPID_SUBJECT") ?? config["Vapid:Subject"] ?? "mailto:notifications@zilox.cloud";
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_publicKey) && !string.IsNullOrWhiteSpace(_privateKey);
    public string? PublicKey => string.IsNullOrWhiteSpace(_publicKey) ? null : _publicKey.Trim();

    public async Task<WebPushResult> SendAsync(
        LoyaltyPushSubscription subscription,
        string title,
        string body,
        string url,
        CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            return new WebPushResult(false, "VAPID_NOT_CONFIGURED");
        }
        if (string.IsNullOrWhiteSpace(subscription.Endpoint) ||
            !subscription.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(subscription.P256dh) ||
            string.IsNullOrWhiteSpace(subscription.Auth))
        {
            return new WebPushResult(false, "NON_HTTPS_OR_MISSING_KEYS");
        }

        try
        {
            var pubBytes = DecodeField("VAPID_PUBLIC_KEY", _publicKey!);
            var privBytes = DecodeField("VAPID_PRIVATE_KEY", _privateKey!);
            var uaPublic = DecodeField("SUB_P256DH", subscription.P256dh);
            var authSecret = DecodeField("SUB_AUTH", subscription.Auth);

            var uri = new Uri(subscription.Endpoint);
            var audience = $"{uri.Scheme}://{uri.Authority}";
            var jwt = CreateVapidJwt(audience, _subject, pubBytes, privBytes, _publicKey!.Trim());

            var payloadJson = JsonSerializer.Serialize(new { title, body, url });
            var encryptedBody = EncryptAes128Gcm(
                Encoding.UTF8.GetBytes(payloadJson),
                uaPublic,
                authSecret);

            using var req = new HttpRequestMessage(HttpMethod.Post, uri);
            req.Content = new ByteArrayContent(encryptedBody);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            req.Content.Headers.ContentEncoding.Add("aes128gcm");
            req.Headers.TryAddWithoutValidation("TTL", "86400");
            req.Headers.TryAddWithoutValidation("Urgency", "high");
            req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={jwt}, k={_publicKey.Trim()}");

            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Gone || res.StatusCode == HttpStatusCode.NotFound)
            {
                subscription.IsActive = false;
                subscription.UpdatedAt = DateTimeOffset.UtcNow;
                return new WebPushResult(false, $"HTTP_{(int)res.StatusCode}_GONE");
            }

            if (!res.IsSuccessStatusCode)
            {
                var err = await res.Content.ReadAsStringAsync(ct);
                _logger.LogWarning("WebPush delivery returned {Status}: {Body}", (int)res.StatusCode, err);
                return new WebPushResult(false, $"HTTP_{(int)res.StatusCode}: {err}");
            }

            return new WebPushResult(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WebPush delivery failed for subscription {SubscriptionId}", subscription.Id);
            return new WebPushResult(false, ex.Message);
        }
    }

    private static string CreateVapidJwt(string audience, string subject, byte[] pubBytes, byte[] privBytes, string publicKeyB64)
    {

        var header = Base64UrlEncode(Encoding.UTF8.GetBytes("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"));
        var exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();
        var payloadObj = new { aud = audience, exp, sub = subject };
        var payload = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj)));
        var unsigned = $"{header}.{payload}";

        var ecParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = privBytes,
            Q = new ECPoint
            {
                X = pubBytes[1..33],
                Y = pubBytes[33..65]
            }
        };

        using var ecdsa = ECDsa.Create(ecParams);
        var sig = ecdsa.SignData(Encoding.UTF8.GetBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{unsigned}.{Base64UrlEncode(sig)}";
    }

    private static byte[] EncryptAes128Gcm(byte[] plaintext, byte[] uaPublic, byte[] authSecret)
    {
        using var localEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var localParams = localEcdh.ExportParameters(false);
        var asPublic = new byte[65];
        asPublic[0] = 0x04;
        Buffer.BlockCopy(localParams.Q.X!, 0, asPublic, 1, 32);
        Buffer.BlockCopy(localParams.Q.Y!, 0, asPublic, 33, 32);

        var uaParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = uaPublic[1..33],
                Y = uaPublic[33..65]
            }
        };
        using var uaEcdh = ECDiffieHellman.Create(uaParams);
        var sharedSecret = localEcdh.DeriveRawSecretAgreement(uaEcdh.PublicKey);

        // RFC 8291 key schedule
        var keyInfo = new byte[14 + 65 + 65];
        Encoding.ASCII.GetBytes("WebPush: info\0", 0, 14, keyInfo, 0);
        Buffer.BlockCopy(uaPublic, 0, keyInfo, 14, 65);
        Buffer.BlockCopy(asPublic, 0, keyInfo, 79, 65);

        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, 32, authSecret, keyInfo);

        var salt = RandomNumberGenerator.GetBytes(16);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        var paddedPlaintext = new byte[plaintext.Length + 1];
        Buffer.BlockCopy(plaintext, 0, paddedPlaintext, 0, plaintext.Length);
        paddedPlaintext[^1] = 0x02;

        var ciphertext = new byte[paddedPlaintext.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(cek, 16))
        {
            aes.Encrypt(nonce, paddedPlaintext, ciphertext, tag);
        }

        // Header: salt(16) + rs(4) + idlen(1) + keyid(65) = 86 bytes
        var output = new byte[86 + ciphertext.Length + tag.Length];
        Buffer.BlockCopy(salt, 0, output, 0, 16);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(16, 4), 4096u);
        output[20] = 65;
        Buffer.BlockCopy(asPublic, 0, output, 21, 65);
        Buffer.BlockCopy(ciphertext, 0, output, 86, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, output, 86 + ciphertext.Length, tag.Length);

        return output;
    }

    private static byte[] DecodeField(string fieldName, string input)
    {
        try
        {
            return Base64UrlDecode(input);
        }
        catch (Exception ex)
        {
            throw new FormatException($"{fieldName} (len={input?.Length ?? 0}): {ex.Message}");
        }
    }

    private static byte[] Base64UrlDecode(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch) || ch == '=' || ch == '"' || ch == '\'') continue;
            if (ch == '-') sb.Append('+');
            else if (ch == '_') sb.Append('/');
            else sb.Append(ch);
        }
        var s = sb.ToString();
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
