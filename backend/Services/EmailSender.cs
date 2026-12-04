using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public sealed class EmailSettings
{
    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string SenderName { get; set; } = "Bontu";
    public string SenderEmail { get; set; } = string.Empty;
    public string AppPassword { get; set; } = string.Empty;
    public string BrevoApiKey { get; set; } = string.Empty;
    public string ResendApiKey { get; set; } = string.Empty;
    public string ResendFromEmail { get; set; } = string.Empty;
}

public sealed record EmailDispatchResult(
    bool Success,
    string? ErrorCode = null,
    bool UsedDevelopmentFallback = false);

public interface IEmailSender
{
    Task<EmailDispatchResult> SendOtpEmailAsync(
        string recipientEmail,
        OtpPurpose purpose,
        string otpCode,
        string? recipientName,
        CancellationToken ct = default);

    Task<EmailDispatchResult> SendEmailAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? devConsoleNotice = null,
        CancellationToken ct = default);
}

public sealed class SmtpEmailSender : IEmailSender
{
    private static readonly TimeSpan TcpConnectTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(12);

    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly IHttpClientFactory? _httpClientFactory;

    public SmtpEmailSender(
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<SmtpEmailSender> logger,
        IHttpClientFactory? httpClientFactory = null)
    {
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    public Task<EmailDispatchResult> SendOtpEmailAsync(
        string recipientEmail,
        OtpPurpose purpose,
        string otpCode,
        string? recipientName,
        CancellationToken ct = default)
    {
        var isReset = purpose == OtpPurpose.PasswordReset;
        var subject = isReset
            ? "Bontu | رمز إعادة تعيين كلمة المرور / Password Reset Code"
            : "Bontu | رمز تأكيد البريد الإلكتروني / Verify Your Email";

        var html = BuildBontuOtpHtml(purpose, otpCode, recipientName);
        var devSummary = $"[Bontu DEV OTP] Purpose={purpose} To={recipientEmail} Code={otpCode}";

        return SendEmailAsync(recipientEmail, subject, html, devSummary, ct);
    }

    public async Task<EmailDispatchResult> SendEmailAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string? devConsoleNotice = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            return new EmailDispatchResult(false, "ERR_STAFF_EMAIL_INVALID");
        }

        var settings = ResolveEmailSettings();

        // 1. HTTPS Email APIs (Port 443 — works on Render Free Tier where outbound SMTP ports 25/465/587 are blocked)
        if (!string.IsNullOrWhiteSpace(settings.BrevoApiKey) && !string.IsNullOrWhiteSpace(settings.SenderEmail))
        {
            return await SendViaBrevoApiAsync(settings, toEmail, subject, htmlBody, ct);
        }

        if (!string.IsNullOrWhiteSpace(settings.ResendApiKey))
        {
            return await SendViaResendApiAsync(settings, toEmail, subject, htmlBody, ct);
        }

        // 2. Fallback check for missing SMTP credentials
        if (string.IsNullOrWhiteSpace(settings.SenderEmail) || string.IsNullOrWhiteSpace(settings.AppPassword))
        {
            if (_environment.IsDevelopment())
            {
                _logger.LogInformation(
                    "Email credentials missing in Development; using console fallback for {Recipient}. {Notice}",
                    toEmail,
                    devConsoleNotice ?? subject);
                Console.WriteLine($"[Bontu Email Fallback - Development] To: {toEmail} | Subject: {subject} | {devConsoleNotice ?? "(body omitted)"}");
                return new EmailDispatchResult(true, null, UsedDevelopmentFallback: true);
            }

            _logger.LogError(
                "Email delivery blocked for {Recipient}: configure BREVO_API_KEY/RESEND_API_KEY or EMAIL_SENDER_EMAIL + EMAIL_APP_PASSWORD.",
                toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_NOT_CONFIGURED");
        }

        // 3. Fast TCP reachability probe (SmtpClient.Timeout is ignored by async SendMailAsync)
        try
        {
            using var tcpProbe = new TcpClient();
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TcpConnectTimeout);
            await tcpProbe.ConnectAsync(settings.SmtpHost, settings.SmtpPort, probeCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(
                "SMTP TCP connect to {Host}:{Port} timed out after {Seconds}s for {Recipient}. Render Free Tier blocks outbound SMTP ports (25/465/587); configure BREVO_API_KEY or RESEND_API_KEY for HTTPS port 443 delivery.",
                settings.SmtpHost,
                settings.SmtpPort,
                TcpConnectTimeout.TotalSeconds,
                toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "SMTP TCP connect to {Host}:{Port} failed for {Recipient}",
                settings.SmtpHost,
                settings.SmtpPort,
                toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }

        // 4. Send via SMTP STARTTLS with bounded timeout
        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(settings.SenderEmail, settings.SenderName, Encoding.UTF8),
                Subject = subject,
                SubjectEncoding = Encoding.UTF8,
                Body = htmlBody,
                BodyEncoding = Encoding.UTF8,
                IsBodyHtml = true
            };
            message.To.Add(new MailAddress(toEmail));

            using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
            {
                EnableSsl = settings.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(settings.SenderEmail, settings.AppPassword),
                Timeout = (int)OperationTimeout.TotalMilliseconds
            };

            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sendCts.CancelAfter(OperationTimeout);
            await client.SendMailAsync(message, sendCts.Token);

            _logger.LogInformation("SMTP email sent successfully to {Recipient}", toEmail);
            return new EmailDispatchResult(true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogError("SMTP SendMailAsync timed out after {Seconds}s for {Recipient}", OperationTimeout.TotalSeconds, toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SMTP email delivery failed for {Recipient} via {Host}:{Port}", toEmail, settings.SmtpHost, settings.SmtpPort);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
    }

    private async Task<EmailDispatchResult> SendViaBrevoApiAsync(
        EmailSettings settings,
        string toEmail,
        string subject,
        string htmlBody,
        CancellationToken ct)
    {
        try
        {
            using var client = _httpClientFactory?.CreateClient() ?? new HttpClient();
            client.Timeout = OperationTimeout;

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            request.Headers.Add("api-key", settings.BrevoApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var payload = new
            {
                sender = new { name = settings.SenderName, email = settings.SenderEmail },
                to = new[] { new { email = toEmail } },
                subject,
                htmlContent = htmlBody
            };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Brevo API email sent successfully to {Recipient}", toEmail);
                return new EmailDispatchResult(true);
            }

            var errBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError("Brevo API email failed for {Recipient} with status {Status}: {Body}", toEmail, (int)response.StatusCode, errBody);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Brevo API email delivery failed for {Recipient}", toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
    }

    private async Task<EmailDispatchResult> SendViaResendApiAsync(
        EmailSettings settings,
        string toEmail,
        string subject,
        string htmlBody,
        CancellationToken ct)
    {
        try
        {
            using var client = _httpClientFactory?.CreateClient() ?? new HttpClient();
            client.Timeout = OperationTimeout;

            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ResendApiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var fromEmail = !string.IsNullOrWhiteSpace(settings.ResendFromEmail)
                ? settings.ResendFromEmail
                : (!string.IsNullOrWhiteSpace(settings.SenderEmail) &&
                   !settings.SenderEmail.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase)
                    ? settings.SenderEmail
                    : "onboarding@resend.dev");

            var payload = new
            {
                from = $"{settings.SenderName} <{fromEmail}>",
                to = new[] { toEmail },
                subject,
                html = htmlBody
            };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Resend API email sent successfully to {Recipient}", toEmail);
                return new EmailDispatchResult(true);
            }

            var errBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError("Resend API email failed for {Recipient} with status {Status}: {Body}", toEmail, (int)response.StatusCode, errBody);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resend API email delivery failed for {Recipient}", toEmail);
            return new EmailDispatchResult(false, "ERR_EMAIL_SEND_FAILED");
        }
    }

    private EmailSettings ResolveEmailSettings()
    {
        var section = _configuration.GetSection("EmailSettings");
        var host = FirstNonEmpty(
            section["SmtpHost"],
            Environment.GetEnvironmentVariable("EMAIL_SMTP_HOST")) ?? "smtp.gmail.com";

        var portRaw = FirstNonEmpty(
            section["SmtpPort"],
            Environment.GetEnvironmentVariable("EMAIL_SMTP_PORT"));
        var port = int.TryParse(portRaw, out var parsedPort) && parsedPort > 0 ? parsedPort : 587;

        var sslRaw = FirstNonEmpty(
            section["EnableSsl"],
            Environment.GetEnvironmentVariable("EMAIL_ENABLE_SSL"));
        var enableSsl = !string.Equals(sslRaw, "false", StringComparison.OrdinalIgnoreCase);

        var senderName = FirstNonEmpty(
            section["SenderName"],
            Environment.GetEnvironmentVariable("EMAIL_SENDER_NAME")) ?? "Bontu";

        var senderEmail = FirstNonEmpty(
            section["SenderEmail"],
            Environment.GetEnvironmentVariable("EMAIL_SENDER_EMAIL"),
            Environment.GetEnvironmentVariable("SMTP_SENDER_EMAIL")) ?? string.Empty;

        var appPassword = FirstNonEmpty(
            section["AppPassword"],
            Environment.GetEnvironmentVariable("EMAIL_APP_PASSWORD"),
            Environment.GetEnvironmentVariable("SMTP_APP_PASSWORD")) ?? string.Empty;

        var brevoApiKey = FirstNonEmpty(
            section["BrevoApiKey"],
            Environment.GetEnvironmentVariable("BREVO_API_KEY"),
            Environment.GetEnvironmentVariable("EMAIL_BREVO_API_KEY")) ?? string.Empty;

        var resendApiKey = FirstNonEmpty(
            section["ResendApiKey"],
            Environment.GetEnvironmentVariable("RESEND_API_KEY"),
            Environment.GetEnvironmentVariable("EMAIL_RESEND_API_KEY")) ?? string.Empty;

        var resendFromEmail = FirstNonEmpty(
            section["ResendFromEmail"],
            Environment.GetEnvironmentVariable("RESEND_FROM_EMAIL")) ?? string.Empty;

        return new EmailSettings
        {
            SmtpHost = host.Trim(),
            SmtpPort = port,
            EnableSsl = enableSsl,
            SenderName = senderName.Trim(),
            SenderEmail = senderEmail.Trim(),
            AppPassword = appPassword.Trim(),
            BrevoApiKey = brevoApiKey.Trim(),
            ResendApiKey = resendApiKey.Trim(),
            ResendFromEmail = resendFromEmail.Trim()
        };
    }

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));

    private static string BuildBontuOtpHtml(OtpPurpose purpose, string otpCode, string? recipientName)
    {
        var encodedCode = WebUtility.HtmlEncode(DigitNormalizer.ToLatinDigits(otpCode));
        var encodedName = string.IsNullOrWhiteSpace(recipientName)
            ? "عميلنا العزيز"
            : WebUtility.HtmlEncode(recipientName.Trim());
        var encodedNameEn = string.IsNullOrWhiteSpace(recipientName)
            ? "there"
            : WebUtility.HtmlEncode(recipientName.Trim());

        var isReset = purpose == OtpPurpose.PasswordReset;
        var titleAr = isReset ? "إعادة تعيين كلمة المرور" : "تأكيد البريد الإلكتروني";
        var introAr = isReset
            ? "تلقّينا طلباً لإعادة تعيين كلمة مرور حسابك في Bontu. استخدم رمز التحقق أدناه لإكمال العملية:"
            : "شكراً لتسجيلك في منصة Bontu. أدخل رمز التحقق المكوّن من 6 أرقام لتفعيل حسابك والمتابعة:";
        var titleEn = isReset ? "Reset Your Password" : "Verify Your Email Address";
        var introEn = isReset
            ? "We received a request to reset your Bontu account password. Enter the 6-digit verification code below:"
            : "Thank you for choosing Bontu. Enter the 6-digit code below to verify your email and activate your workspace:";

        return $@"<!DOCTYPE html>
<html lang=""ar"">
<head>
  <meta charset=""utf-8"" />
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
  <title>{titleAr} - Bontu</title>
</head>
<body style=""margin:0;padding:0;background-color:#EFF0EB;font-family:'Segoe UI',Tahoma,Arial,sans-serif;color:#18181b;"">
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""padding:32px 16px;"">
    <tr>
      <td align=""center"">
        <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""max-width:560px;background-color:#ffffff;border:1px solid #e4e4e7;border-radius:16px;overflow:hidden;"">
          <tr>
            <td style=""background:linear-gradient(135deg,#6000FF 0%,#5200db 100%);padding:24px 28px;text-align:center;"">
              <div style=""display:inline-block;padding:6px 14px;border-radius:999px;background-color:rgba(255,255,255,0.16);color:#ffffff;font-size:12px;font-weight:700;letter-spacing:0.04em;"">
                BONTU CLOUD PLATFORM
              </div>
              <h1 style=""margin:12px 0 0 0;color:#ffffff;font-size:20px;font-weight:700;"">{titleAr}</h1>
            </td>
          </tr>
          <tr>
            <td dir=""rtl"" style=""padding:28px 28px 18px 28px;text-align:right;"">
              <p style=""margin:0 0 10px 0;font-size:15px;font-weight:700;color:#18181b;"">مرحباً {encodedName}،</p>
              <p style=""margin:0 0 22px 0;font-size:14px;line-height:1.7;color:#52525b;"">{introAr}</p>
              <div dir=""ltr"" style=""background-color:#f5f0ff;border:1px solid #dac4ff;border-radius:12px;padding:18px;text-align:center;margin:0 0 18px 0;"">
                <span style=""font-size:32px;font-weight:800;letter-spacing:10px;color:#6000FF;display:inline-block;"">{encodedCode}</span>
              </div>
              <p style=""margin:0;font-size:12px;line-height:1.6;color:#71717a;"">
                صلاحية هذا الرمز <strong>10 دقائق</strong> فقط. لا تشارك هذا الرمز مع أي شخص، بما في ذلك فريق الدعم.
              </p>
            </td>
          </tr>
          <tr>
            <td style=""padding:0 28px;"">
              <hr style=""border:none;border-top:1px solid #e4e4e7;margin:0;"" />
            </td>
          </tr>
          <tr>
            <td dir=""ltr"" style=""padding:18px 28px 26px 28px;text-align:left;"">
              <p style=""margin:0 0 6px 0;font-size:13px;font-weight:700;color:#18181b;"">{titleEn}</p>
              <p style=""margin:0 0 10px 0;font-size:12px;line-height:1.6;color:#52525b;"">Hi {encodedNameEn}, {introEn}</p>
              <p style=""margin:0;font-size:11px;line-height:1.5;color:#71717a;"">
                This code expires in <strong>10 minutes</strong>. Never share it with anyone. If you did not request this, you can safely ignore this email.
              </p>
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>";
    }
}
