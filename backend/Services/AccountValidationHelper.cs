using System.Text.RegularExpressions;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// Unified account input normalization and validation tailored for Iraqi-market deployments.
/// Accepts English letters, Western digits, Arabic letters, spaces, dot, underscore, hyphen, @, and +.
/// </summary>
public static class AccountValidationHelper
{
    public const int DefaultMinPasswordLength = 6;
    public const int StrongPasswordMinLength = 8;
    public const int CashierPinMinLength = 4;

    private static readonly Regex UsernamePattern = new(
        @"^[\u0600-\u06FFa-zA-Z0-9._@+\-\s]{2,100}$",
        RegexOptions.Compiled);

    private static readonly Regex PhonePattern = new(
        @"^[0-9+\-\s()]{4,25}$",
        RegexOptions.Compiled);

    public static string NormalizeUsername(string? raw, string? tenantSlug = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var latin = DigitNormalizer.ToLatinDigits(raw).Trim();
        var collapsed = Regex.Replace(latin, @"\s+", " ").Trim();

        if (!string.IsNullOrWhiteSpace(tenantSlug))
        {
            var suffix = "@" + tenantSlug.Trim().ToLowerInvariant();
            if (collapsed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && collapsed.Length > suffix.Length)
            {
                collapsed = collapsed[..^suffix.Length].Trim();
            }
        }

        return collapsed.ToLowerInvariant();
    }

    public static (bool IsValid, string? ErrorCode) ValidateUsername(string? normalizedUsername)
    {
        if (string.IsNullOrWhiteSpace(normalizedUsername))
        {
            return (false, "ERR_USERNAME_REQUIRED");
        }

        if (!UsernamePattern.IsMatch(normalizedUsername))
        {
            return (false, "ERR_INVALID_USERNAME");
        }

        return (true, null);
    }

    public static string NormalizePassword(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        return DigitNormalizer.ToLatinDigits(raw).Trim();
    }

    public static (bool IsValid, string? ErrorCode, int MinLength) ValidatePassword(
        string? rawPassword,
        int minLength = DefaultMinPasswordLength)
    {
        var normalized = NormalizePassword(rawPassword);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length < minLength)
        {
            return (false, "ERR_PASSWORD_TOO_SHORT", minLength);
        }

        return (true, null, minLength);
    }

    public static (bool IsValid, string? ErrorCode, int MinLength) ValidateStrongPassword(string? rawPassword)
    {
        var normalized = NormalizePassword(rawPassword);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length < StrongPasswordMinLength)
        {
            return (false, "ERR_PASSWORD_TOO_WEAK", StrongPasswordMinLength);
        }

        bool hasLetter = normalized.Any(char.IsLetter);
        bool hasDigit = normalized.Any(char.IsDigit);
        if (!hasLetter || !hasDigit)
        {
            return (false, "ERR_PASSWORD_TOO_WEAK", StrongPasswordMinLength);
        }

        return (true, null, StrongPasswordMinLength);
    }

    public static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DigitNormalizer.ToLatinDigits(raw).Trim();
    }

    public static bool IsValidPhone(string? normalizedPhone)
    {
        if (string.IsNullOrWhiteSpace(normalizedPhone))
        {
            return true;
        }

        return PhonePattern.IsMatch(normalizedPhone);
    }

    public static string CompactPhoneDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var latin = DigitNormalizer.ToLatinDigits(raw);
        var digits = new string(latin.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("00964", StringComparison.Ordinal))
        {
            digits = digits[5..];
        }
        else if (digits.StartsWith("964", StringComparison.Ordinal) && digits.Length > 10)
        {
            digits = digits[3..];
        }

        return digits.TrimStart('0');
    }

    public static bool PhonesMatch(string? storedPhone, string? inputPhone)
    {
        var a = CompactPhoneDigits(storedPhone);
        var b = CompactPhoneDigits(inputPhone);
        return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(a, b, StringComparison.Ordinal);
    }
}
