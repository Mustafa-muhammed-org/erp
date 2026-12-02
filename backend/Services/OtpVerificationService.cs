using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ERP.Warehouse.Api.Services;

public sealed record OtpIssueResult(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode = null,
    int? RetryAfterSeconds = null,
    bool UsedDevelopmentFallback = false);

public sealed record OtpVerifyResult(
    bool Success,
    int HttpStatusCode,
    string? ErrorCode = null,
    int? RemainingAttempts = null);

public interface IOtpVerificationService
{
    string NormalizeEmail(string? rawEmail);
    bool IsValidEmail(string? normalizedEmail);

    Task<OtpIssueResult> IssueAndSendAsync(
        string rawEmail,
        OtpPurpose purpose,
        string? recipientName,
        bool sendEmail,
        CancellationToken ct = default);

    Task<OtpVerifyResult> VerifyAndConsumeAsync(
        string rawEmail,
        OtpPurpose purpose,
        string rawCode,
        CancellationToken ct = default);
}

public sealed class OtpVerificationService : IOtpVerificationService
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromHours(1);
    public const int MaxRequestsPerHour = 5;
    public const int MaxVerificationAttempts = 5;

    private static readonly Regex EmailPattern = new(
        @"^[^\s@]+@[^\s@]+\.[^\s@]+$",
        RegexOptions.Compiled);

    private static readonly Regex SixDigitOtpPattern = new(
        @"^[0-9]{6}$",
        RegexOptions.Compiled);

    private static readonly object MemoryRateLimitSync = new();

    private readonly AppDbContext _context;
    private readonly IEmailSender _emailSender;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<OtpVerificationService> _logger;

    public OtpVerificationService(
        AppDbContext context,
        IEmailSender emailSender,
        IMemoryCache memoryCache,
        ILogger<OtpVerificationService> logger)
    {
        _context = context;
        _emailSender = emailSender;
        _memoryCache = memoryCache;
        _logger = logger;
    }

    public string NormalizeEmail(string? rawEmail)
    {
        if (string.IsNullOrWhiteSpace(rawEmail))
        {
            return string.Empty;
        }

        return DigitNormalizer.ToLatinDigits(rawEmail).Trim().ToLowerInvariant();
    }

    public bool IsValidEmail(string? normalizedEmail) =>
        !string.IsNullOrWhiteSpace(normalizedEmail) &&
        normalizedEmail.Length <= 150 &&
        EmailPattern.IsMatch(normalizedEmail);

    public async Task<OtpIssueResult> IssueAndSendAsync(
        string rawEmail,
        OtpPurpose purpose,
        string? recipientName,
        bool sendEmail,
        CancellationToken ct = default)
    {
        var email = NormalizeEmail(rawEmail);
        if (!IsValidEmail(email))
        {
            return new OtpIssueResult(false, StatusCodes.Status400BadRequest, "ERR_STAFF_EMAIL_INVALID");
        }

        var nowUtc = DateTime.UtcNow;
        var purposeName = purpose.ToString();

        // Check memory cache rate-limit tracker too so non-existent email requests (sendEmail = false)
        // observe the exact same cooldown/hourly throttling behavior without revealing email existence.
        var (cacheLimited, cacheRetryAfter) = CheckMemoryRateLimit(email, purposeName, nowUtc);
        if (cacheLimited)
        {
            return new OtpIssueResult(false, StatusCodes.Status429TooManyRequests, "ERR_OTP_RATE_LIMITED", cacheRetryAfter);
        }

        if (!sendEmail)
        {
            RecordMemoryRateLimit(email, purposeName, nowUtc);
            return new OtpIssueResult(true, StatusCodes.Status200OK);
        }

        var oneHourAgo = nowUtc.Subtract(RateLimitWindow);
        var recentForEmail = await _context.OtpVerifications
            .Where(o => o.Email == email && o.CreatedAtUtc >= oneHourAgo)
            .OrderByDescending(o => o.CreatedAtUtc)
            .Select(o => new { o.Purpose, o.CreatedAtUtc })
            .ToListAsync(ct);

        if (recentForEmail.Count >= MaxRequestsPerHour)
        {
            var oldest = recentForEmail[^1].CreatedAtUtc;
            var retryAfter = Math.Max(1, (int)Math.Ceiling((oldest.Add(RateLimitWindow) - nowUtc).TotalSeconds));
            return new OtpIssueResult(false, StatusCodes.Status429TooManyRequests, "ERR_OTP_RATE_LIMITED", retryAfter);
        }

        var latestForPurpose = recentForEmail.FirstOrDefault(o => o.Purpose == purposeName);
        if (latestForPurpose != null)
        {
            var cooldownEnds = latestForPurpose.CreatedAtUtc.Add(ResendCooldown);
            if (cooldownEnds > nowUtc)
            {
                var retryAfter = Math.Max(1, (int)Math.Ceiling((cooldownEnds - nowUtc).TotalSeconds));
                return new OtpIssueResult(false, StatusCodes.Status429TooManyRequests, "ERR_OTP_RATE_LIMITED", retryAfter);
            }
        }

        var code = GenerateSixDigitCode();
        var codeHash = HashCode(email, purpose, code);

        await using var tx = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            await _context.OtpVerifications
                .Where(o => o.Email == email && o.Purpose == purposeName && !o.IsUsed)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.IsUsed, true), ct);

            _context.OtpVerifications.Add(new OtpVerification
            {
                Id = Guid.NewGuid(),
                Email = email,
                Purpose = purposeName,
                CodeHash = codeHash,
                ExpiresAtUtc = nowUtc.Add(CodeLifetime),
                AttemptsCount = 0,
                IsUsed = false,
                CreatedAtUtc = nowUtc
            });

            await _context.SaveChangesAsync(ct);

            var dispatch = await _emailSender.SendOtpEmailAsync(email, purpose, code, recipientName, ct);
            if (!dispatch.Success)
            {
                await tx.RollbackAsync(ct);
                return new OtpIssueResult(
                    false,
                    StatusCodes.Status503ServiceUnavailable,
                    dispatch.ErrorCode ?? "ERR_EMAIL_SEND_FAILED");
            }

            await tx.CommitAsync(ct);
            RecordMemoryRateLimit(email, purposeName, nowUtc);
            return new OtpIssueResult(true, StatusCodes.Status200OK, UsedDevelopmentFallback: dispatch.UsedDevelopmentFallback);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            _logger.LogError(ex, "Failed issuing {Purpose} OTP for {Email}", purposeName, email);
            return new OtpIssueResult(false, StatusCodes.Status500InternalServerError, "ERR_OTP_ISSUE_FAILED");
        }
    }

    public async Task<OtpVerifyResult> VerifyAndConsumeAsync(
        string rawEmail,
        OtpPurpose purpose,
        string rawCode,
        CancellationToken ct = default)
    {
        var email = NormalizeEmail(rawEmail);
        if (!IsValidEmail(email))
        {
            return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_STAFF_EMAIL_INVALID");
        }

        var cleanCode = DigitNormalizer.ToLatinDigits(rawCode ?? string.Empty).Trim();
        if (!SixDigitOtpPattern.IsMatch(cleanCode))
        {
            return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_OTP_INVALID");
        }

        var purposeName = purpose.ToString();
        var nowUtc = DateTime.UtcNow;

        var ownedTx = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            var activeOtp = await _context.OtpVerifications
                .FromSqlInterpolated($@"
                    SELECT * FROM otp_verifications
                    WHERE email = {email}
                      AND purpose = {purposeName}
                      AND is_used = FALSE
                    ORDER BY created_at_utc DESC
                    LIMIT 1
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (activeOtp == null)
            {
                if (ownedTx != null) await ownedTx.CommitAsync(ct);
                return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_OTP_INVALID");
            }

            if (activeOtp.ExpiresAtUtc <= nowUtc)
            {
                activeOtp.IsUsed = true;
                await _context.SaveChangesAsync(ct);
                if (ownedTx != null) await ownedTx.CommitAsync(ct);
                return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_OTP_EXPIRED");
            }

            if (activeOtp.AttemptsCount >= MaxVerificationAttempts)
            {
                activeOtp.IsUsed = true;
                await _context.SaveChangesAsync(ct);
                if (ownedTx != null) await ownedTx.CommitAsync(ct);
                return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_OTP_INVALID", RemainingAttempts: 0);
            }

            var expectedHash = HashCode(email, purpose, cleanCode);
            var expectedBytes = Encoding.UTF8.GetBytes(expectedHash);
            var storedBytes = Encoding.UTF8.GetBytes(activeOtp.CodeHash);

            var matched = expectedBytes.Length == storedBytes.Length &&
                          CryptographicOperations.FixedTimeEquals(expectedBytes, storedBytes);

            if (!matched)
            {
                activeOtp.AttemptsCount += 1;
                if (activeOtp.AttemptsCount >= MaxVerificationAttempts)
                {
                    activeOtp.IsUsed = true;
                }
                await _context.SaveChangesAsync(ct);
                if (ownedTx != null) await ownedTx.CommitAsync(ct);

                var remaining = Math.Max(0, MaxVerificationAttempts - activeOtp.AttemptsCount);
                return new OtpVerifyResult(false, StatusCodes.Status400BadRequest, "ERR_OTP_INVALID", RemainingAttempts: remaining);
            }

            activeOtp.IsUsed = true;
            await _context.SaveChangesAsync(ct);
            if (ownedTx != null)
            {
                await ownedTx.CommitAsync(ct);
            }

            return new OtpVerifyResult(true, StatusCodes.Status200OK);
        }
        catch
        {
            if (ownedTx != null)
            {
                await ownedTx.RollbackAsync(ct);
            }
            throw;
        }
        finally
        {
            if (ownedTx != null)
            {
                await ownedTx.DisposeAsync();
            }
        }
    }

    private (bool Limited, int RetryAfterSeconds) CheckMemoryRateLimit(string email, string purposeName, DateTime nowUtc)
    {
        lock (MemoryRateLimitSync)
        {
            if (_memoryCache.TryGetValue(RateLimitKey(email), out List<(string Purpose, DateTime AtUtc)>? entries) && entries != null)
            {
                var oneHourAgo = nowUtc.Subtract(RateLimitWindow);
                entries.RemoveAll(e => e.AtUtc < oneHourAgo);

                if (entries.Count >= MaxRequestsPerHour)
                {
                    var retryAfter = Math.Max(1, (int)Math.Ceiling((entries[0].AtUtc.Add(RateLimitWindow) - nowUtc).TotalSeconds));
                    return (true, retryAfter);
                }

                var lastSamePurpose = entries.LastOrDefault(e => e.Purpose == purposeName);
                if (lastSamePurpose != default)
                {
                    var cooldownEnds = lastSamePurpose.AtUtc.Add(ResendCooldown);
                    if (cooldownEnds > nowUtc)
                    {
                        var retryAfter = Math.Max(1, (int)Math.Ceiling((cooldownEnds - nowUtc).TotalSeconds));
                        return (true, retryAfter);
                    }
                }
            }
        }

        return (false, 0);
    }

    private void RecordMemoryRateLimit(string email, string purposeName, DateTime nowUtc)
    {
        var key = RateLimitKey(email);
        var oneHourAgo = nowUtc.Subtract(RateLimitWindow);
        lock (MemoryRateLimitSync)
        {
            var entries = _memoryCache.Get<List<(string Purpose, DateTime AtUtc)>>(key) ?? new List<(string, DateTime)>();
            entries.RemoveAll(e => e.AtUtc < oneHourAgo);
            entries.Add((purposeName, nowUtc));
            _memoryCache.Set(key, entries, RateLimitWindow);
        }
    }

    private static string RateLimitKey(string email) => $"otp_rl:{email}";

    private static string GenerateSixDigitCode()
    {
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return value.ToString("D6", CultureInfo.InvariantCulture);
    }

    private static string HashCode(string normalizedEmail, OtpPurpose purpose, string sixDigitCode)
    {
        var material = $"{purpose}:{normalizedEmail}:{sixDigitCode}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
