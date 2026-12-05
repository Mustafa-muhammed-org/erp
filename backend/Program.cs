using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using ERP.Warehouse.Api.Authorization;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Domain.Constants;
using ERP.Warehouse.Api.Hubs;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Configure Dynamic Port for Render & Cloud Environments
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrEmpty(port))
{
    builder.WebHost.UseUrls($"http://+:{port}");
}

// Add Controllers and Swagger
builder.Services.AddControllers(options =>
{
    options.Filters.Add<NormalizeDigitsActionFilter>();
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "ERP Warehouse & Inventory API", Version = "v1" });
});

// Add HttpContext & Multi-Tenant Provider (STRICTLY Scoped, NEVER Singleton)
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, TenantProvider>();

// Configure PostgreSQL via EF Core with Render DATABASE_URL support
var rawConnectionString = Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? builder.Configuration.GetConnectionString("DefaultConnection") 
    ?? "Host=localhost;Port=5432;Database=erp_warehouse;Username=postgres;Password=postgres";

var connectionString = ParsePostgreSqlConnectionString(rawConnectionString);

const string EntityAlignmentScript = "24_entity_model_alignment.sql";

// Adds tables/columns the entity model maps but older scripts never created. Idempotent.
void RunEntityAlignmentScript(ILogger logger)
{
    var path = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "database", "scripts", EntityAlignmentScript),
        Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", EntityAlignmentScript),
        Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", EntityAlignmentScript),
        Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", EntityAlignmentScript)
    }.FirstOrDefault(File.Exists);
    if (path == null) return;
    try { ExecRaw(File.ReadAllText(path)); }
    catch (Exception ex) { logger.LogWarning(ex, "Entity model alignment script failed."); }
}

// Runs raw SQL scripts directly through Npgsql. EF's ExecuteSqlRaw treats '{' and '}'
// as format placeholders, which breaks scripts containing JSON literals or braces.
void ExecRaw(string sql)
{
    using var conn = new Npgsql.NpgsqlConnection(connectionString);
    conn.Open();
    using var cmd = conn.CreateCommand();
    cmd.CommandText = sql;
    cmd.CommandTimeout = 300;
    cmd.ExecuteNonQuery();
}

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

// Configure Redis Cache & Optional SignalR Backplane
var redisConnection = Environment.GetEnvironmentVariable("REDIS_URL") 
    ?? builder.Configuration.GetConnectionString("Redis") 
    ?? "localhost:6379";
ConnectionMultiplexer? redisMultiplexer = null;
try
{
    redisMultiplexer = ConnectionMultiplexer.Connect(redisConnection);
    builder.Services.AddSingleton<IConnectionMultiplexer>(redisMultiplexer);
}
catch
{
    // Redis connection fallback for development/free environments
}

var signalRBuilder = builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});
if (redisMultiplexer != null && redisMultiplexer.IsConnected)
{
    signalRBuilder.AddStackExchangeRedis(redisConnection, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("zilox_erp_");
    });
}

// Register Business Services
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IZiloxConnectionRegistry, ZiloxConnectionRegistry>();
builder.Services.AddScoped<IBranchContextService, BranchContextService>();
builder.Services.AddScoped<IBranchService, BranchService>();
builder.Services.AddScoped<IStockTransferService, StockTransferService>();
builder.Services.AddScoped<IInventoryBatchService, InventoryBatchService>();
builder.Services.AddHostedService<ExpiryScannerBackgroundService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<IPaymentAccountResolver, PaymentAccountResolver>();
builder.Services.AddScoped<IDiscountEngineService, DiscountEngineService>();
builder.Services.AddScoped<ITenantFeatureService, TenantFeatureService>();
builder.Services.AddScoped<ITenantPlanService, TenantPlanService>();
builder.Services.AddScoped<IFeatureGateService, FeatureGateService>();
builder.Services.AddScoped<IPlanEntitlementResolver, PlanEntitlementResolver>();
builder.Services.AddScoped<IProfitabilityEngineService, ProfitabilityEngineService>();
builder.Services.AddScoped<IProfitabilityCacheInvalidator>(sp =>
    (ProfitabilityEngineService)sp.GetRequiredService<IProfitabilityEngineService>());
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IQuotationService, QuotationService>();
builder.Services.AddScoped<IPriceListService, PriceListService>();
builder.Services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();
builder.Services.AddScoped<ISerialTrackingService, SerialTrackingService>();
builder.Services.AddScoped<ISalesReturnService, SalesReturnService>();
builder.Services.AddScoped<ILoyaltyService, LoyaltyService>();
builder.Services.AddHttpClient<IWebPushService, WebPushService>();
builder.Services.AddScoped<ILoyaltyRewardsService, LoyaltyRewardsService>();
builder.Services.AddScoped<IPartnersService, PartnersService>();
builder.Services.AddScoped<IRecurringExpenseService, RecurringExpenseService>();
builder.Services.AddHostedService<RecurringExpenseBackgroundWorker>();
builder.Services.AddScoped<IShiftAutomationService, ShiftAutomationService>();
builder.Services.AddHostedService<ShiftSchedulerBackgroundService>();
builder.Services.AddScoped<IInvoiceOcrService, GeminiInvoiceOcrService>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<IRealtimeEventPublisher, RealtimeEventPublisher>();
builder.Services.AddScoped<ITenantSequenceGenerator, TenantSequenceGenerator>();
builder.Services.AddScoped<IProductImportService, ProductImportService>();
builder.Services.AddScoped<ITenantBackupService, TenantBackupService>();
builder.Services.AddScoped<ITenantResetService, TenantResetService>();
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
builder.Services.AddScoped<ISessionValidationService, SessionValidationService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<IOtpVerificationService, OtpVerificationService>();
builder.Services.AddScoped<IWarehouseFloorPlanService, WarehouseFloorPlanService>();
builder.Services.AddScoped<IDefectiveItemsService, DefectiveItemsService>();
builder.Services.AddScoped<IGoodsReceiptService, GoodsReceiptService>();
builder.Services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
builder.Services.AddHttpClient<ERP.Warehouse.Api.Services.Delivery.AlWaseetDeliveryProvider>();
builder.Services.AddHttpClient<ERP.Warehouse.Api.Services.Delivery.PrimeDeliveryProvider>();
builder.Services.AddScoped<ERP.Warehouse.Api.Services.Delivery.IDeliveryProviderAdapterFactory, ERP.Warehouse.Api.Services.Delivery.DeliveryProviderAdapterFactory>();
builder.Services.AddScoped<IDeliveryService, DeliveryService>();
builder.Services.AddHostedService<ERP.Warehouse.Api.Services.Delivery.DeliverySyncBackgroundWorker>();

// JWT Authentication Configuration
var signingKey = JwtKeyHelper.CreateSymmetricKey(builder.Configuration);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = signingKey,
        ValidateIssuer = false,
        ValidateAudience = false,
        ClockSkew = TimeSpan.Zero
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) &&
                path.StartsWithSegments("/hubs/zilox", StringComparison.OrdinalIgnoreCase))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var validator = context.HttpContext.RequestServices.GetService<ISessionValidationService>();
            if (validator == null || context.Principal == null)
            {
                return;
            }

            var outcome = await validator.ValidateTokenAsync(
                context.Principal,
                context.HttpContext.RequestAborted);

            if (!outcome.IsValid)
            {
                var failureCode = outcome.ErrorCode ?? "ERR_SESSION_REVOKED";
                context.HttpContext.Items["AuthFailureCode"] = failureCode;
                context.Fail(failureCode);
            }
        },
        OnChallenge = async context =>
        {
            var failureCode = context.HttpContext.Items["AuthFailureCode"] as string;
            if (!string.IsNullOrEmpty(failureCode) && !context.Response.HasStarted)
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    errorCode = failureCode,
                    domain = "AUTH"
                });
            }
        }
    };
});

// Policy-Based Authorization (RBAC)
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    options.AddPolicy("Permissions.Dashboard.View", policy =>
        policy.RequireClaim("Permission", Permissions.DashboardView));

    options.AddPolicy("Permissions.Inventory.View", policy =>
        policy.RequireClaim("Permission", Permissions.InventoryView));

    options.AddPolicy("Permissions.Inventory.Manage", policy =>
        policy.RequireClaim("Permission", Permissions.InventoryManage));

    options.AddPolicy("Permissions.Inventory.CostPrice.View", policy =>
        policy.RequireClaim("Permission", Permissions.InventoryCostPriceView));

    options.AddPolicy("Permissions.Transfers.Manage", policy =>
        policy.RequireClaim("Permission", Permissions.TransfersManage));

    options.AddPolicy("Permissions.StockCounts.Manage", policy =>
        policy.RequireClaim("Permission", Permissions.StockCountsManage));

    options.AddPolicy("Permissions.Pos.Terminal.Access", policy =>
        policy.RequireClaim("Permission", Permissions.PosTerminalAccess));

    options.AddPolicy("Permissions.Shifts.Manage", policy =>
        policy.RequireClaim("Permission", Permissions.ShiftsManage));

    options.AddPolicy("Permissions.Invoices.Manage", policy =>
        policy.RequireClaim("Permission", Permissions.InvoicesManage));

    options.AddPolicy("Permissions.Finance.Ledger", policy =>
        policy.RequireClaim("Permission", Permissions.FinanceLedger));

    options.AddPolicy("Permissions.Reports.Executive", policy =>
        policy.RequireClaim("Permission", Permissions.ReportsExecutive));

    options.AddPolicy("Permissions.Settings.Audit", policy =>
        policy.RequireClaim("Permission", Permissions.SettingsAudit));
});

// CORS: only origins listed in configuration may make credentialed cross-origin calls.
// The dashboard is served from the same origin as the API (and through the Vite proxy in
// development), so the default is an empty list = same-origin only.
// Configure with Cors__AllowedOrigins__0=https://app.example.com (array) or
// Cors__AllowedOrigins=https://a.example.com,https://b.example.com (comma-separated).
var corsSection = builder.Configuration.GetSection("Cors:AllowedOrigins");
var configuredOrigins = corsSection.GetChildren().Any()
    ? corsSection.GetChildren().Select(c => c.Value ?? string.Empty)
    : (corsSection.Value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var allowedCorsOrigins = configuredOrigins
    .Select(o => o.Trim().TrimEnd('/'))
    .Where(o => o.Length > 0)
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();
foreach (var origin in allowedCorsOrigins)
{
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri)
        || (originUri.Scheme != Uri.UriSchemeHttps && originUri.Scheme != Uri.UriSchemeHttp)
        || originUri.AbsolutePath != "/"
        || !string.IsNullOrEmpty(originUri.Query))
    {
        throw new InvalidOperationException(
            $"Invalid CORS origin '{origin}' in Cors:AllowedOrigins. Use scheme://host[:port] with no path, e.g. https://app.example.com.");
    }
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("ConfiguredOrigins", policy =>
    {
        policy.WithOrigins(allowedCorsOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();
    });
});

var app = builder.Build();

var enableSwagger = app.Environment.IsDevelopment() 
    || string.Equals(Environment.GetEnvironmentVariable("ENABLE_SWAGGER"), "true", StringComparison.OrdinalIgnoreCase);

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "ERP API v1");
        c.RoutePrefix = "swagger";
    });
}

// Enable Static Files for Serving the React/Vite Single Page Application
var wwwrootDir = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!Directory.Exists(wwwrootDir))
{
    wwwrootDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");
}

if (Directory.Exists(wwwrootDir))
{
    var fileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(wwwrootDir);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = fileProvider,
        OnPrepareResponse = ctx =>
        {
            if (string.Equals(ctx.File.Name, "index.html", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                ctx.Context.Response.Headers.Pragma = "no-cache";
                ctx.Context.Response.Headers.Expires = "0";
            }
        }
    });
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseCors("ConfiguredOrigins");
app.UseAuthentication();
app.UseAuthorization();

// Strict Tenant Context Guard: Authenticated non-platform users must carry a valid tenant_id claim
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isTenantApi = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/v1/public/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/public/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/super-admin/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/v1/super-admin/", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase);

        if (isTenantApi)
        {
            var tenantProvider = context.RequestServices.GetRequiredService<ITenantProvider>();
            if (!tenantProvider.IsPlatformSuperAdmin && (!tenantProvider.CurrentTenantId.HasValue || tenantProvider.CurrentTenantId.Value == Guid.Empty))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    errorCode = "ERR_INVALID_TENANT_CONTEXT",
                    domain = "AUTH"
                });
                return;
            }
        }
    }

    await next();
});

// Zero-Trust Read-Only Support Session Guard
app.Use(async (context, next) =>
{
    var isSupportSession = string.Equals(context.User.FindFirst("support_session")?.Value, "true", StringComparison.OrdinalIgnoreCase);
    if (isSupportSession)
    {
        var tokenIdRaw = context.User.FindFirst("support_token_id")?.Value;
        if (Guid.TryParse(tokenIdRaw, out var supportTokenId))
        {
            var db = context.RequestServices.GetRequiredService<AppDbContext>();
            var now = DateTimeOffset.UtcNow;
            var stillActive = await db.TenantSupportTokens
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(t => t.Id == supportTokenId && t.RevokedAt == null && t.ExpiresAt > now);
            if (!stillActive)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    errorCode = "ERR_SUPPORT_CODE_INVALID_OR_EXPIRED",
                    domain = "PRIVACY"
                });
                return;
            }
        }

        var method = context.Request.Method;
        var path = context.Request.Path.Value ?? string.Empty;
        var isSafeMethod = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
        var isAllowedSupportMutation = path.EndsWith("/logout", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/company/privacy/revoke", StringComparison.OrdinalIgnoreCase);

        if (!isSafeMethod && !isAllowedSupportMutation)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                errorCode = "ERR_SUPPORT_SESSION_READ_ONLY",
                domain = "PRIVACY"
            });
            return;
        }
    }

    await next();
});

app.MapControllers();
app.MapHub<ZiloXHub>("/hubs/zilox");
app.MapHub<LoyaltyPublicHub>("/hubs/loyalty-public").AllowAnonymous();

// Health Check Endpoint for Desktop Host, Load Balancer & Render
app.MapGet("/health", () => Results.Ok(new 
{ 
    status = "Healthy", 
    timestamp = DateTime.UtcNow, 
    service = "ZiloX ERP API",
    version = "2.0.0" 
})).AllowAnonymous();

// Config Status Endpoint — PlatformSuperAdmin only, no key prefixes exposed
app.MapGet("/api/config/status", async (IConfiguration config, IHttpClientFactory httpFactory, bool? probe) =>
{
    static string DescribeKey(string? k)
    {
        var t = k?.Trim();
        return string.IsNullOrWhiteSpace(t) ? "NOT SET" : "SET";
    }

    var envGemini = Environment.GetEnvironmentVariable("GEMINI_API_KEY")?.Trim();
    var envGeminiDouble = Environment.GetEnvironmentVariable("Gemini__ApiKey")?.Trim();
    var cfgGemini = config["Gemini:ApiKey"]?.Trim();
    var geminiKey = !string.IsNullOrWhiteSpace(envGemini) ? envGemini : (cfgGemini ?? envGeminiDouble);

    object? probeResult = null;
    if (probe == true && !string.IsNullOrWhiteSpace(geminiKey))
    {
        try
        {
            var client = httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-flash-lite-latest:generateContent?key={Uri.EscapeDataString(geminiKey)}";
            using var content = new StringContent("{\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":\"ping\"}]}]}", Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync(url, content);
            var body = await resp.Content.ReadAsStringAsync();
            probeResult = new { status = (int)resp.StatusCode, ok = resp.IsSuccessStatusCode, body = body.Length > 400 ? body[..400] : body };
        }
        catch (Exception ex)
        {
            probeResult = new { error = ex.Message };
        }
    }

    return Results.Ok(new
    {
        gemini_key_configured = !string.IsNullOrWhiteSpace(geminiKey),
        gemini_model = config["Gemini:Model"] ?? "not set",
        env_GEMINI_API_KEY = DescribeKey(envGemini),
        env_Gemini__ApiKey = DescribeKey(envGeminiDouble),
        config_Gemini_ApiKey = DescribeKey(cfgGemini),
        probe = probeResult
    });
}).RequireAuthorization(p => p.RequireRole("PlatformSuperAdmin"));

// Fallback to index.html for React SPA Routes (e.g. /dashboard, /inventory, /pos)
app.MapFallback(async context =>
{
    var path = context.Request.Path.Value ?? "";
    if (path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) || 
        path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 404;
        return;
    }

    var targetWwwroot = Directory.Exists(wwwrootDir) ? wwwrootDir : Path.Combine(AppContext.BaseDirectory, "wwwroot");
    var indexPath = Path.Combine(targetWwwroot, "index.html");

    if (File.Exists(indexPath))
    {
        if (path.StartsWith("/l/", StringComparison.OrdinalIgnoreCase))
        {
            var rawSlug = path[3..].Trim('/').Split('/')[0];
            if (!string.IsNullOrWhiteSpace(rawSlug) && !rawSlug.Contains('.'))
            {
                var cleanSlug = Uri.UnescapeDataString(rawSlug).Trim().ToLowerInvariant();
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var ls = await db.LoyaltySettings.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(x => x.PublicSlug != null && x.PublicSlug.ToLower() == cleanSlug);
                var tenant = ls?.TenantId != null
                    ? await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ls.TenantId.Value && t.IsActive)
                    : await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Slug.ToLower() == cleanSlug && t.IsActive);

                if (tenant != null)
                {
                    if (ls == null)
                    {
                        ls = await db.LoyaltySettings.IgnoreQueryFilters().AsNoTracking()
                            .FirstOrDefaultAsync(x => x.TenantId == tenant.Id);
                    }
                    var appName = !string.IsNullOrWhiteSpace(ls?.AppDisplayName)
                        ? ls!.AppDisplayName!
                        : (tenant.Name.Length <= 14 ? tenant.Name : tenant.Name[..14].TrimEnd());
                    var brandHex = !string.IsNullOrWhiteSpace(ls?.BrandColorHex) ? ls!.BrandColorHex : "#2563EB";
                    var effectiveSlug = !string.IsNullOrWhiteSpace(ls?.PublicSlug) ? ls!.PublicSlug! : tenant.Slug;
                    var encodedSlug = Uri.EscapeDataString(effectiveSlug);
                    var safeTitle = System.Net.WebUtility.HtmlEncode(appName);
                    var safeHex = System.Net.WebUtility.HtmlEncode(brandHex);

                    var html = await File.ReadAllTextAsync(indexPath);
                    html = System.Text.RegularExpressions.Regex.Replace(
                        html,
                        @"<title>.*?</title>",
                        $"<title>{safeTitle}</title>",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

                    // Strip platform manifest, icons, and branding meta tags so iOS/Android see ONLY the store's branding
                    html = System.Text.RegularExpressions.Regex.Replace(
                        html,
                        @"<link\b[^>]*\brel\s*=\s*[""'](?:manifest|apple-touch-icon(?:-precomposed)?|(?:shortcut\s+)?icon)[""'][^>]*\/?>",
                        string.Empty,
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    html = System.Text.RegularExpressions.Regex.Replace(
                        html,
                        @"<meta\b[^>]*\b(?:name|property)\s*=\s*[""'](?:apple-mobile-web-app-title|apple-mobile-web-app-capable|application-name|theme-color|msapplication-TileColor|og:title|og:description|og:image|description)[""'][^>]*\/?>",
                        string.Empty,
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                    var pwaMeta = $"\n    <link rel=\"manifest\" href=\"/api/public/loyalty/{encodedSlug}/manifest.webmanifest\" />"
                        + $"\n    <link rel=\"icon\" type=\"image/png\" sizes=\"192x192\" href=\"/api/public/loyalty/{encodedSlug}/icon/192\" />"
                        + $"\n    <link rel=\"apple-touch-icon\" sizes=\"192x192\" href=\"/api/public/loyalty/{encodedSlug}/icon/192\" />"
                        + $"\n    <meta name=\"apple-mobile-web-app-capable\" content=\"yes\" />"
                        + $"\n    <meta name=\"apple-mobile-web-app-title\" content=\"{safeTitle}\" />"
                        + $"\n    <meta name=\"application-name\" content=\"{safeTitle}\" />"
                        + $"\n    <meta name=\"theme-color\" content=\"{safeHex}\" />"
                        + $"\n    <meta property=\"og:title\" content=\"{safeTitle}\" />"
                        + $"\n    <meta property=\"og:image\" content=\"/api/public/loyalty/{encodedSlug}/icon/512\" />";

                    html = html.Replace("</head>", pwaMeta + "\n  </head>", StringComparison.OrdinalIgnoreCase);
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync(html);
                    return;
                }
            }
        }

        context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers.Expires = "0";
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(indexPath);
    }
    else
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync("<h1>ZiloX ERP API is Running</h1><p>Frontend assets are being prepared. Access <a href='/swagger'>Swagger API Documentation</a> or <a href='/health'>Health Check</a>.</p>");
    }
}).AllowAnonymous();

// Automatic Database Schema Bootstrap on Startup
using (var scope = app.Services.CreateScope())
{
    try
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        
        logger.LogInformation("Verifying PostgreSQL database schema connectivity...");
        if (dbContext.Database.CanConnect())
        {
            int count;
            using (var conn = new Npgsql.NpgsqlConnection(connectionString))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'warehouses';";
                count = Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
            }

            try
            {
                ExecRaw(@"
                    CREATE TABLE IF NOT EXISTS warehouse_shelves (
                        id uuid PRIMARY KEY,
                        tenant_id uuid NULL,
                        warehouse_id uuid NOT NULL,
                        name varchar(200) NOT NULL,
                        code varchar(50) NULL,
                        notes text NULL,
                        max_capacity int NULL,
                        is_active boolean NOT NULL DEFAULT true,
                        created_at timestamptz NOT NULL DEFAULT NOW(),
                        updated_at timestamptz NULL
                    );
                    CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh ON warehouse_shelves (tenant_id, warehouse_id);
                    ALTER TABLE IF EXISTS warehouse_stock ADD COLUMN IF NOT EXISTS shelf_id uuid NULL;
                ");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Warehouse shelves startup DDL check warning.");
            }

            if (count == 0)
            {
                logger.LogInformation("Database tables not found. Executing automatic initialization scripts...");
                string? databaseDir = new[]
                {
                    Path.Combine(AppContext.BaseDirectory, "database"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database")
                }.FirstOrDefault(d => File.Exists(Path.Combine(d, "render_full_init.sql")));

                if (databaseDir != null)
                {
                    // Numbered migrations first, then the consolidated script. Some numbered
                    // scripts depend on tables only the consolidated script creates, so any
                    // script that fails on the first pass is retried once at the end.
                    var scriptsDir = Path.Combine(databaseDir, "scripts");
                    var ordered = (Directory.Exists(scriptsDir)
                            ? Directory.GetFiles(scriptsDir, "*.sql")
                                .Where(f => !f.EndsWith(EntityAlignmentScript, StringComparison.Ordinal))
                                .OrderBy(f => f, StringComparer.Ordinal)
                            : Enumerable.Empty<string>())
                        .Append(Path.Combine(databaseDir, "render_full_init.sql"))
                        .ToList();

                    var failed = new List<string>();
                    foreach (var file in ordered)
                    {
                        try { ExecRaw(File.ReadAllText(file)); }
                        catch { failed.Add(file); }
                    }
                    foreach (var file in failed)
                    {
                        try { ExecRaw(File.ReadAllText(file)); }
                        catch (Exception retryEx)
                        {
                            logger.LogWarning(retryEx, "Initialization script {Script} failed.", Path.GetFileName(file));
                        }
                    }
                    RunEntityAlignmentScript(logger);
                    logger.LogInformation("Database schema initialized from {Dir}.", databaseDir);
                }
                else
                {
                    logger.LogWarning("render_full_init.sql not found in search paths. Skipping auto-migration.");
                }
            }
            else
            {
                logger.LogInformation("Database schema is already initialized ({Count} tables verified).", count);
                RunEntityAlignmentScript(logger);
                // Idempotently ensure incremental columns exist on existing databases
                ExecRaw(@"
                    ALTER TABLE IF EXISTS warehouses
                        ADD COLUMN IF NOT EXISTS storage_type VARCHAR(30) NOT NULL DEFAULT 'Standard';
                    ALTER TABLE IF EXISTS products
                        ADD COLUMN IF NOT EXISTS requires_serial_number BOOLEAN NOT NULL DEFAULT FALSE,
                        ADD COLUMN IF NOT EXISTS warranty_months INT NOT NULL DEFAULT 0,
                        ADD COLUMN IF NOT EXISTS is_bundle BOOLEAN NOT NULL DEFAULT FALSE;
                    ALTER TABLE IF EXISTS customers
                        ADD COLUMN IF NOT EXISTS tenant_id UUID,
                        ADD COLUMN IF NOT EXISTS price_list_id UUID;
                    ALTER TABLE IF EXISTS users
                        ADD COLUMN IF NOT EXISTS avatar_url VARCHAR(255) NULL;
                ");

                try
                {
                    ExecRaw(@"
                        CREATE TABLE IF NOT EXISTS warehouse_shelves (
                            id UUID PRIMARY KEY,
                            tenant_id UUID NULL,
                            warehouse_id UUID NOT NULL,
                            name VARCHAR(150) NOT NULL,
                            code VARCHAR(50) NULL,
                            notes TEXT NULL,
                            max_capacity INT NULL,
                            is_active BOOLEAN NOT NULL DEFAULT TRUE,
                            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            updated_at TIMESTAMPTZ NULL
                        );
                        ALTER TABLE IF EXISTS warehouse_shelves
                            ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
                            ADD COLUMN IF NOT EXISTS warehouse_id UUID NULL,
                            ADD COLUMN IF NOT EXISTS name VARCHAR(150) NULL,
                            ADD COLUMN IF NOT EXISTS code VARCHAR(50) NULL,
                            ADD COLUMN IF NOT EXISTS notes TEXT NULL,
                            ADD COLUMN IF NOT EXISTS max_capacity INT NULL,
                            ADD COLUMN IF NOT EXISTS is_active BOOLEAN NOT NULL DEFAULT TRUE,
                            ADD COLUMN IF NOT EXISTS created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NULL,
                            ADD COLUMN IF NOT EXISTS created_by VARCHAR(150) NULL;
                        DO $$
                        DECLARE
                            col_name TEXT;
                        BEGIN
                            FOREACH col_name IN ARRAY ARRAY['code', 'notes', 'max_capacity', 'zone', 'aisle', 'rack', 'level', 'bin_code', 'shelf_type', 'status', 'updated_at', 'created_by']
                            LOOP
                                IF EXISTS (
                                    SELECT 1 FROM information_schema.columns
                                    WHERE table_name = 'warehouse_shelves'
                                      AND column_name = col_name
                                      AND is_nullable = 'NO'
                                ) THEN
                                    EXECUTE format('ALTER TABLE warehouse_shelves ALTER COLUMN %I DROP NOT NULL', col_name);
                                END IF;
                            END LOOP;
                        END $$;
                        CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh ON warehouse_shelves (tenant_id, warehouse_id);
                        DROP INDEX IF EXISTS ux_warehouse_shelves_tenant_wh_code;
                        CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouse_shelves_tenant_wh_code_partial
                            ON warehouse_shelves (tenant_id, warehouse_id, LOWER(code))
                            WHERE code IS NOT NULL AND code <> '' AND is_active = TRUE;
                        ALTER TABLE IF EXISTS warehouse_stock
                            ADD COLUMN IF NOT EXISTS shelf_id UUID NULL;
                    ");
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Warehouse shelves startup DDL reconciliation warning.");
                }

                ExecRaw(@"
                    CREATE TABLE IF NOT EXISTS recurring_expenses (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NULL,
                        title VARCHAR(200) NOT NULL,
                        category VARCHAR(150) NOT NULL,
                        amount NUMERIC(18, 4) NOT NULL,
                        frequency VARCHAR(30) NOT NULL DEFAULT 'Monthly',
                        day_of_month INT NULL,
                        day_of_week INT NULL,
                        interval_days INT NULL,
                        next_due_date TIMESTAMPTZ NOT NULL,
                        last_executed_date TIMESTAMPTZ NULL,
                        execution_mode VARCHAR(30) NOT NULL DEFAULT 'RemindAndConfirm',
                        is_active BOOLEAN NOT NULL DEFAULT TRUE,
                        is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
                        notes VARCHAR(1000) NULL,
                        created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );
                    CREATE INDEX IF NOT EXISTS ix_recurring_expenses_tenant_due
                        ON recurring_expenses (tenant_id, is_active, is_deleted, next_due_date);
                ");

                void RunScriptSafe(string scriptFileName)
                {
                    string[] scriptPaths =
                    {
                        Path.Combine(AppContext.BaseDirectory, "database", "scripts", scriptFileName),
                        Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", scriptFileName),
                        Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", scriptFileName),
                        Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", scriptFileName)
                    };
                    var scriptPath = scriptPaths.FirstOrDefault(File.Exists);
                    if (scriptPath == null) return;
                    try
                    {
                        ExecRaw(File.ReadAllText(scriptPath));
                    }
                    catch (Exception scriptEx)
                    {
                        logger.LogWarning(scriptEx, "Incremental SQL script {Script} warning (non-fatal).", scriptFileName);
                    }
                }

                RunScriptSafe("13_profit_based_customer_loyalty.sql");
                RunScriptSafe("14_loyalty_rewards_store_and_digital_wallet.sql");
                RunScriptSafe("15_partners_and_profit_distribution.sql");
                RunScriptSafe("16_recurring_operating_expenses.sql");
                RunScriptSafe("18_recurring_budget_cap_and_treasury_ledger.sql");
                RunScriptSafe("19_serial_warranty_lifecycle.sql");
                RunScriptSafe("20_purchase_treasury_and_supplier_payments.sql");
                RunScriptSafe("22_warehouse_shelves.sql");
                RunScriptSafe("25_shelf_zone_and_status.sql");
                RunScriptSafe("26_warehouse_floor_plan.sql");
                RunScriptSafe("27_warehouse_floor_layout_dimensions.sql");
                RunScriptSafe("21_treasury_vouchers_and_accounts.sql");
                RunScriptSafe("28_treasury_account_details.sql");
                RunScriptSafe("29_purchase_stock_schema_alignment.sql");
                RunScriptSafe("30_cashier_shifts_and_automation.sql");
                RunScriptSafe("31_plan_entitlements_and_ui_visibility.sql");
                RunScriptSafe("32_superadmin_platform_billing_and_plans.sql");
                RunScriptSafe("33_vouchers_customer_supplier_ledger.sql");
                RunScriptSafe("34_tenant_scoped_unique_indexes.sql");
                RunScriptSafe("35_zero_trust_support_and_reset.sql");
                RunScriptSafe("36_white_label_loyalty_pwa.sql");
                RunScriptSafe("37_loyalty_pin_security.sql");
                RunScriptSafe("38_loyalty_push_subscriptions.sql");
                RunScriptSafe("39_expand_sales_invoice_payment_methods.sql");
                RunScriptSafe("40_installment_loyalty_and_returns.sql");
                RunScriptSafe("41_tenant_scoped_customers_code.sql");
                RunScriptSafe("42_tenant_tax_settings.sql");
                RunScriptSafe("43_loyalty_rewards_catalog_toggle.sql");
                RunScriptSafe("44_defective_items_quarantine.sql");
                RunScriptSafe("45_tenant_sequences.sql");
                RunScriptSafe("46_user_refresh_tokens.sql");
                RunScriptSafe("47_security_stamp_revocation.sql");
                RunScriptSafe("48_otp_verifications.sql");
                RunScriptSafe("49_multi_branch_architecture.sql");
                RunScriptSafe("50_internal_store_stock_and_warehouse_links.sql");
                // 51 is not run on existing databases: its legacy "Main Warehouse" merge moved stock
                // without stock movements and deleted warehouses at every boot. 58 carries its schema part.
                RunScriptSafe("58_warehouse_location_type_schema.sql");
                RunScriptSafe("52_categories_default_protection.sql");
                RunScriptSafe("53_staff_warehouse_scope_and_prep_slip.sql");
                RunScriptSafe("54_stock_count_drafts.sql");
                RunScriptSafe("55_dispatch_and_goods_receipt.sql");
                RunScriptSafe("56_opening_balances.sql");
                RunScriptSafe("57_unified_delivery_system.sql");
                RunScriptSafe("59_branch_payment_accounts.sql");
                RunScriptSafe("58_warehouse_fulfillment_returns.sql");
                RunScriptSafe("60_batch_and_expiry_tracking.sql");
                RunScriptSafe("61_operating_expenses_profitability_engine.sql");
                RunScriptSafe("60_rma_invoice_item_link.sql");
            }

            // Always ensure recurring_expenses table exists (runs regardless of DB init state)
            try
            {
                string[] recScriptPaths =
                {
                    Path.Combine(AppContext.BaseDirectory, "database", "scripts", "16_recurring_operating_expenses.sql"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", "16_recurring_operating_expenses.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", "16_recurring_operating_expenses.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", "16_recurring_operating_expenses.sql")
                };
                var recScriptPath = recScriptPaths.FirstOrDefault(File.Exists);
                if (recScriptPath != null)
                {
                    ExecRaw(File.ReadAllText(recScriptPath));
                }
                else
                {
                    ExecRaw(@"
                        CREATE TABLE IF NOT EXISTS recurring_expenses (
                            id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                            tenant_id UUID NULL,
                            title VARCHAR(200) NOT NULL,
                            category VARCHAR(150) NOT NULL,
                            amount NUMERIC(18, 4) NOT NULL,
                            frequency VARCHAR(30) NOT NULL DEFAULT 'Monthly',
                            day_of_month INT NULL,
                            day_of_week INT NULL,
                            interval_days INT NULL,
                            next_due_date TIMESTAMPTZ NOT NULL,
                            last_executed_date TIMESTAMPTZ NULL,
                            execution_mode VARCHAR(30) NOT NULL DEFAULT 'RemindAndConfirm',
                            is_active BOOLEAN NOT NULL DEFAULT TRUE,
                            is_deleted BOOLEAN NOT NULL DEFAULT FALSE,
                            notes VARCHAR(1000) NULL,
                            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                        );
                        CREATE INDEX IF NOT EXISTS ix_recurring_expenses_tenant_due
                            ON recurring_expenses (tenant_id, is_active, is_deleted, next_due_date);
                        ALTER TABLE IF EXISTS expense_vouchers
                            ADD COLUMN IF NOT EXISTS recurring_expense_id UUID NULL;
                    ");
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Recurring expenses always-run DDL warning (non-fatal).");
            }

            // Always ensure shift_configurations & cashier_shifts tables exist (runs regardless of DB init state)
            try
            {
                string[] shiftScriptPaths =
                {
                    Path.Combine(AppContext.BaseDirectory, "database", "scripts", "30_cashier_shifts_and_automation.sql"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", "30_cashier_shifts_and_automation.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", "30_cashier_shifts_and_automation.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", "30_cashier_shifts_and_automation.sql")
                };
                var shiftScriptPath = shiftScriptPaths.FirstOrDefault(File.Exists);
                if (shiftScriptPath != null)
                {
                    ExecRaw(File.ReadAllText(shiftScriptPath));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cashier shifts always-run DDL warning (non-fatal).");
            }

            // Always ensure tenant subscription & backup columns + immutable audit_logs exist
            try
            {
                ExecRaw(@"
                    ALTER TABLE IF EXISTS tenants
                        ADD COLUMN IF NOT EXISTS plan_type INT NOT NULL DEFAULT 2,
                        ADD COLUMN IF NOT EXISTS billing_cycle_type INT NOT NULL DEFAULT 1,
                        ADD COLUMN IF NOT EXISTS subscription_expires_at TIMESTAMPTZ NULL,
                        ADD COLUMN IF NOT EXISTS last_backup_at TIMESTAMPTZ NULL,
                        ADD COLUMN IF NOT EXISTS ui_visibility_json jsonb NULL;

                    CREATE TABLE IF NOT EXISTS platform_plan_configs (
                        plan_key VARCHAR(30) PRIMARY KEY,
                        monthly_price_iqd NUMERIC(18, 4) NOT NULL DEFAULT 0,
                        annual_price_iqd NUMERIC(18, 4) NOT NULL DEFAULT 0,
                        monthly_price_usd NUMERIC(18, 4) NOT NULL DEFAULT 0,
                        annual_price_usd NUMERIC(18, 4) NOT NULL DEFAULT 0,
                        max_users INT NULL,
                        max_warehouses INT NULL,
                        max_branches INT NULL,
                        monthly_ai_requests INT NOT NULL DEFAULT 0,
                        included_features_json jsonb NULL,
                        updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );

                    CREATE TABLE IF NOT EXISTS platform_billing_payments (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL,
                        tenant_name VARCHAR(200) NOT NULL,
                        plan_tier VARCHAR(30) NOT NULL,
                        billing_cycle VARCHAR(20) NOT NULL DEFAULT 'Monthly',
                        amount NUMERIC(18, 4) NOT NULL,
                        currency VARCHAR(10) NOT NULL DEFAULT 'IQD',
                        payment_method VARCHAR(30) NOT NULL DEFAULT 'Cash',
                        receipt_number VARCHAR(80) NOT NULL,
                        notes VARCHAR(500) NULL,
                        paid_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        recorded_by VARCHAR(150) NULL,
                        created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );

                    CREATE TABLE IF NOT EXISTS audit_logs (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NULL,
                        user_id VARCHAR(100) NULL,
                        username VARCHAR(200) NOT NULL DEFAULT '',
                        action VARCHAR(100) NOT NULL,
                        entity_name VARCHAR(100) NOT NULL,
                        entity_id VARCHAR(100) NOT NULL,
                        old_values JSONB NULL,
                        new_values JSONB NULL,
                        ip_address VARCHAR(45) NULL,
                        timestamp TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );
                    ALTER TABLE IF EXISTS audit_logs
                        ADD COLUMN IF NOT EXISTS tenant_id UUID NULL,
                        ADD COLUMN IF NOT EXISTS username VARCHAR(200) NULL,
                        ADD COLUMN IF NOT EXISTS ip_address VARCHAR(45) NULL,
                        ADD COLUMN IF NOT EXISTS timestamp TIMESTAMPTZ NOT NULL DEFAULT NOW();
                    ALTER TABLE IF EXISTS audit_logs DISABLE ROW LEVEL SECURITY;
                    ALTER TABLE IF EXISTS audit_logs ALTER COLUMN action TYPE VARCHAR(100);
                    ALTER TABLE IF EXISTS audit_logs ALTER COLUMN username TYPE VARCHAR(200);
                    CREATE INDEX IF NOT EXISTS ix_audit_logs_tenant_created ON audit_logs (tenant_id, timestamp DESC);
                    CREATE INDEX IF NOT EXISTS idx_audit_logs_tenant_entity ON audit_logs(tenant_id, entity_name, entity_id);
                    CREATE INDEX IF NOT EXISTS idx_audit_logs_timestamp ON audit_logs(timestamp DESC);
                ");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Tenant subscription columns always-run DDL warning (non-fatal).");
            }

            // Ensure ledger/stock_movements immutability trigger functions allow SuperAdmin transactional resets
            try
            {
                ExecRaw(@"
                    CREATE OR REPLACE FUNCTION prevent_audit_tampering()
                    RETURNS TRIGGER AS $$
                    BEGIN
                        IF TG_OP = 'DELETE' AND current_setting('erp.internal_system_reset', true) = 'active' THEN
                            RETURN OLD;
                        END IF;
                        RAISE EXCEPTION 'ERR.DATABASE.SECURITY.IMMUTABLE_AUDIT_LOG_MODIFICATION_PROHIBITED';
                    END;
                    $$ LANGUAGE plpgsql;

                    CREATE OR REPLACE FUNCTION fn_prevent_ledger_modification()
                    RETURNS TRIGGER AS $$
                    BEGIN
                        IF TG_OP = 'DELETE' AND current_setting('erp.internal_system_reset', true) = 'active' THEN
                            RETURN OLD;
                        END IF;
                        RAISE EXCEPTION 'ERR_LEDGER_IMMUTABLE'
                            USING ERRCODE = 'P0001',
                                  DETAIL = 'ERR_LEDGER_IMMUTABLE';
                    END;
                    $$ LANGUAGE plpgsql;
                ");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Reset-aware trigger reconciliation warning (non-fatal).");
            }

            // Always ensure user_refresh_tokens table exists (runs regardless of DB init state)
            try
            {
                ExecRaw(@"
                    CREATE TABLE IF NOT EXISTS user_refresh_tokens (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                        tenant_id UUID NULL REFERENCES tenants(id),
                        token_hash VARCHAR(128) NOT NULL,
                        family_id UUID NOT NULL,
                        expires_at TIMESTAMPTZ NOT NULL,
                        created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        revoked_at TIMESTAMPTZ NULL,
                        replaced_by_hash VARCHAR(128) NULL,
                        revoked_reason VARCHAR(100) NULL
                    );
                    CREATE UNIQUE INDEX IF NOT EXISTS uq_user_refresh_tokens_token_hash
                        ON user_refresh_tokens (token_hash);
                    CREATE INDEX IF NOT EXISTS ix_user_refresh_tokens_tenant_user_active
                        ON user_refresh_tokens (tenant_id, user_id, expires_at DESC)
                        WHERE revoked_at IS NULL;
                    CREATE INDEX IF NOT EXISTS ix_user_refresh_tokens_user_active
                        ON user_refresh_tokens (user_id, expires_at DESC)
                        WHERE revoked_at IS NULL;
                    ALTER TABLE IF EXISTS users
                        ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', ''),
                        ADD COLUMN IF NOT EXISTS email_confirmed BOOLEAN NOT NULL DEFAULT TRUE;
                    ALTER TABLE IF EXISTS tenants
                        ADD COLUMN IF NOT EXISTS security_stamp VARCHAR(64) NOT NULL DEFAULT replace(gen_random_uuid()::text, '-', '');
                    CREATE TABLE IF NOT EXISTS otp_verifications (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        email VARCHAR(150) NOT NULL,
                        purpose VARCHAR(32) NOT NULL CHECK (purpose IN ('EmailVerification', 'PasswordReset')),
                        code_hash VARCHAR(128) NOT NULL,
                        expires_at_utc TIMESTAMPTZ NOT NULL,
                        attempts_count INT NOT NULL DEFAULT 0 CHECK (attempts_count >= 0),
                        is_used BOOLEAN NOT NULL DEFAULT FALSE,
                        created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );
                    CREATE INDEX IF NOT EXISTS ix_otp_verifications_email_purpose_created
                        ON otp_verifications (email, purpose, created_at_utc DESC);
                    CREATE INDEX IF NOT EXISTS ix_otp_verifications_active_lookup
                        ON otp_verifications (email, purpose, is_used, expires_at_utc DESC)
                        WHERE is_used = FALSE;
                ");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "user_refresh_tokens always-run DDL warning (non-fatal).");
            }

            // Always ensure Multi-Branch architecture tables, columns, and BR-01 backfill exist
            // (must run regardless of DB init state and inside Docker where database/scripts may not be copied)
            try
            {
                ExecRaw(@"
                    CREATE TABLE IF NOT EXISTS branches (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        code VARCHAR(30) NOT NULL,
                        name VARCHAR(150) NOT NULL,
                        city VARCHAR(120) NULL,
                        address VARCHAR(300) NULL,
                        phone VARCHAR(50) NULL,
                        default_warehouse_id UUID NULL,
                        default_cash_box_id UUID NULL,
                        is_main_branch BOOLEAN NOT NULL DEFAULT FALSE,
                        is_active BOOLEAN NOT NULL DEFAULT TRUE,
                        created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        CONSTRAINT uq_branches_tenant_code UNIQUE (tenant_id, code)
                    );
                    CREATE INDEX IF NOT EXISTS ix_branches_tenant_active
                        ON branches (tenant_id, is_active);

                    ALTER TABLE IF EXISTS users
                        ADD COLUMN IF NOT EXISTS all_branches BOOLEAN NOT NULL DEFAULT FALSE;

                    CREATE TABLE IF NOT EXISTS user_branches (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
                        branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        CONSTRAINT uq_user_branches_user_branch UNIQUE (user_id, branch_id)
                    );
                    CREATE INDEX IF NOT EXISTS ix_user_branches_tenant_user
                        ON user_branches (tenant_id, user_id);
                    CREATE INDEX IF NOT EXISTS ix_user_branches_tenant_branch
                        ON user_branches (tenant_id, branch_id);

                    ALTER TABLE IF EXISTS warehouses
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        ADD COLUMN IF NOT EXISTS location VARCHAR(255) NULL,
                        ADD COLUMN IF NOT EXISTS type VARCHAR(20) NOT NULL DEFAULT 'STORE',
                        ADD COLUMN IF NOT EXISTS storage_type VARCHAR(30) NOT NULL DEFAULT 'Standard',
                        ADD COLUMN IF NOT EXISTS total_capacity NUMERIC(12, 2) DEFAULT 10000.00;
                    ALTER TABLE IF EXISTS warehouses
                        DROP CONSTRAINT IF EXISTS warehouses_code_key;
                    DROP INDEX IF EXISTS ix_warehouses_code;
                    CREATE UNIQUE INDEX IF NOT EXISTS ix_warehouses_tenant_code
                        ON warehouses (tenant_id, code)
                        WHERE tenant_id IS NOT NULL;
                    CREATE INDEX IF NOT EXISTS ix_warehouses_tenant_branch
                        ON warehouses (tenant_id, branch_id);

                    ALTER TABLE IF EXISTS cash_boxes
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        ADD COLUMN IF NOT EXISTS account_type VARCHAR(30) NOT NULL DEFAULT 'Cashbox',
                        ADD COLUMN IF NOT EXISTS account_subtype VARCHAR(30) NULL,
                        ADD COLUMN IF NOT EXISTS is_default_pos BOOLEAN NOT NULL DEFAULT FALSE,
                        ADD COLUMN IF NOT EXISTS wallet_or_account_number VARCHAR(100) NULL,
                        ADD COLUMN IF NOT EXISTS notes VARCHAR(500) NULL;
                    CREATE INDEX IF NOT EXISTS ix_cash_boxes_tenant_branch
                        ON cash_boxes (tenant_id, branch_id);

                    ALTER TABLE IF EXISTS sales_invoices
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_sales_invoices_tenant_branch_date
                        ON sales_invoices (tenant_id, branch_id, created_at DESC);

                    ALTER TABLE IF EXISTS rma_return_requests
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_rma_return_requests_tenant_branch
                        ON rma_return_requests (tenant_id, branch_id);

                    ALTER TABLE IF EXISTS purchase_bills
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_purchase_bills_tenant_branch_date
                        ON purchase_bills (tenant_id, branch_id, invoice_date DESC);

                    ALTER TABLE IF EXISTS treasury_transactions
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_treasury_transactions_tenant_branch_date
                        ON treasury_transactions (tenant_id, branch_id, voucher_date DESC);

                    ALTER TABLE IF EXISTS stock_movements
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_stock_movements_tenant_branch_date
                        ON stock_movements (tenant_id, branch_id, movement_date DESC);

                    ALTER TABLE IF EXISTS cashier_shifts
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL;
                    CREATE INDEX IF NOT EXISTS ix_cashier_shifts_tenant_branch_status
                        ON cashier_shifts (tenant_id, branch_id, status);

                    CREATE TABLE IF NOT EXISTS stock_transfers (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        transfer_number VARCHAR(50) NOT NULL,
                        from_branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        from_warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
                        to_branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        to_warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
                        status VARCHAR(24) NOT NULL DEFAULT 'InTransit'
                            CHECK (status IN ('InTransit', 'Completed', 'Cancelled')),
                        notes VARCHAR(500) NULL,
                        dispatched_by_user_id UUID NULL,
                        dispatched_by VARCHAR(150) NOT NULL DEFAULT 'System',
                        dispatched_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        received_by_user_id UUID NULL,
                        received_by VARCHAR(150) NULL,
                        received_at_utc TIMESTAMPTZ NULL,
                        cancelled_by_user_id UUID NULL,
                        cancelled_by VARCHAR(150) NULL,
                        cancelled_at_utc TIMESTAMPTZ NULL,
                        cancel_reason VARCHAR(500) NULL,
                        created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        CONSTRAINT uq_stock_transfers_tenant_number UNIQUE (tenant_id, transfer_number)
                    );
                    CREATE INDEX IF NOT EXISTS ix_stock_transfers_tenant_status
                        ON stock_transfers (tenant_id, status, created_at_utc DESC);
                    CREATE INDEX IF NOT EXISTS ix_stock_transfers_from_branch
                        ON stock_transfers (tenant_id, from_branch_id, status);
                    CREATE INDEX IF NOT EXISTS ix_stock_transfers_to_branch
                        ON stock_transfers (tenant_id, to_branch_id, status);

                    CREATE TABLE IF NOT EXISTS stock_transfer_items (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        transfer_id UUID NOT NULL REFERENCES stock_transfers(id) ON DELETE CASCADE,
                        product_id UUID NOT NULL REFERENCES products(id) ON DELETE RESTRICT,
                        quantity INT NOT NULL CHECK (quantity > 0),
                        unit_cost NUMERIC(18, 4) NOT NULL DEFAULT 0.0000
                    );
                    CREATE INDEX IF NOT EXISTS ix_stock_transfer_items_transfer
                        ON stock_transfer_items (transfer_id);

                    CREATE TABLE IF NOT EXISTS tenant_sequences (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        entity_key VARCHAR(64) NOT NULL,
                        prefix VARCHAR(16) NOT NULL,
                        last_number BIGINT NOT NULL DEFAULT 0 CHECK (last_number >= 0),
                        padding_length INTEGER NOT NULL DEFAULT 4 CHECK (padding_length BETWEEN 1 AND 12),
                        created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
                    );
                    CREATE UNIQUE INDEX IF NOT EXISTS uq_tenant_sequences_tenant_entity
                        ON tenant_sequences (tenant_id, entity_key);
                ");

                ExecRaw(@"
                    INSERT INTO branches (
                        id, tenant_id, code, name, default_warehouse_id, default_cash_box_id, is_main_branch, is_active, created_at_utc, updated_at_utc
                    )
                    SELECT
                        gen_random_uuid(),
                        t.id,
                        'BR-01',
                        'الفرع الرئيسي',
                        (SELECT w.id FROM warehouses w WHERE w.tenant_id = t.id AND w.is_active = TRUE ORDER BY CASE WHEN UPPER(w.code) = 'WH-01' THEN 0 ELSE 1 END, w.created_at LIMIT 1),
                        (SELECT cb.id FROM cash_boxes cb WHERE cb.tenant_id = t.id AND cb.is_active = TRUE ORDER BY CASE WHEN cb.is_default_pos THEN 0 ELSE 1 END, CASE WHEN UPPER(cb.code) = 'CB-01' THEN 0 ELSE 1 END, cb.created_at LIMIT 1),
                        TRUE,
                        TRUE,
                        NOW(),
                        NOW()
                    FROM tenants t
                    WHERE NOT EXISTS (
                        SELECT 1 FROM branches b WHERE b.tenant_id = t.id
                    );

                    INSERT INTO tenant_sequences (id, tenant_id, entity_key, prefix, last_number, padding_length, created_at, updated_at)
                    SELECT gen_random_uuid(), b.tenant_id, 'Branch', 'BR-', 1, 2, NOW(), NOW()
                    FROM (SELECT DISTINCT tenant_id FROM branches) b
                    ON CONFLICT (tenant_id, entity_key) DO UPDATE
                        SET last_number = GREATEST(tenant_sequences.last_number, 1),
                            updated_at = NOW();

                    UPDATE users
                    SET all_branches = TRUE
                    WHERE tenant_id IS NOT NULL
                      AND (
                          UPPER(COALESCE(role::text, '')) IN ('SUPERADMIN', 'PLATFORMSUPERADMIN')
                          OR UPPER(COALESCE(branch_id, '')) = 'ALL'
                      );

                    WITH main_branches AS (
                        SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                        FROM branches
                        ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                    )
                    INSERT INTO user_branches (id, tenant_id, user_id, branch_id, created_at_utc)
                    SELECT gen_random_uuid(), u.tenant_id, u.id, mb.main_branch_id, NOW()
                    FROM users u
                    JOIN main_branches mb ON u.tenant_id = mb.tenant_id
                    WHERE u.tenant_id IS NOT NULL
                      AND NOT EXISTS (
                          SELECT 1 FROM user_branches ub WHERE ub.user_id = u.id AND ub.branch_id = mb.main_branch_id
                      );

                    WITH main_branches AS (
                        SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                        FROM branches
                        ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                    )
                    UPDATE warehouses w
                    SET branch_id = mb.main_branch_id
                    FROM main_branches mb
                    WHERE w.tenant_id = mb.tenant_id AND w.branch_id IS NULL;

                    WITH main_branches AS (
                        SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                        FROM branches
                        ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                    )
                    UPDATE cash_boxes cb
                    SET branch_id = COALESCE(
                        (SELECT w.branch_id FROM warehouses w WHERE w.id = cb.warehouse_id LIMIT 1),
                        mb.main_branch_id
                    )
                    FROM main_branches mb
                    WHERE cb.tenant_id = mb.tenant_id AND cb.branch_id IS NULL;

                    WITH main_branches AS (
                        SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                        FROM branches
                        ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                    )
                    UPDATE sales_invoices si
                    SET branch_id = COALESCE(
                        (SELECT w.branch_id FROM warehouses w WHERE w.id = si.warehouse_id LIMIT 1),
                        mb.main_branch_id
                    )
                    FROM main_branches mb
                    WHERE si.tenant_id = mb.tenant_id AND si.branch_id IS NULL;

                    DO $$
                    BEGIN
                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'rma_return_requests') THEN
                            WITH main_branches AS (
                                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                FROM branches
                                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                            )
                            UPDATE rma_return_requests r
                            SET branch_id = COALESCE(
                                (SELECT si.branch_id FROM sales_invoices si WHERE si.id = r.invoice_id LIMIT 1),
                                (SELECT w.branch_id FROM warehouses w WHERE w.id = r.warehouse_id LIMIT 1),
                                mb.main_branch_id
                            )
                            FROM main_branches mb
                            WHERE r.tenant_id = mb.tenant_id AND r.branch_id IS NULL;
                        END IF;

                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'purchase_bills') THEN
                            WITH main_branches AS (
                                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                FROM branches
                                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                            )
                            UPDATE purchase_bills pb
                            SET branch_id = COALESCE(
                                (SELECT w.branch_id FROM warehouses w WHERE w.id = pb.target_warehouse_id LIMIT 1),
                                mb.main_branch_id
                            )
                            FROM main_branches mb
                            WHERE pb.tenant_id = mb.tenant_id AND pb.branch_id IS NULL;
                        END IF;

                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'treasury_transactions') THEN
                            WITH main_branches AS (
                                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                FROM branches
                                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                            )
                            UPDATE treasury_transactions tt
                            SET branch_id = COALESCE(
                                (SELECT cb.branch_id FROM cash_boxes cb WHERE cb.id = tt.cash_box_id LIMIT 1),
                                mb.main_branch_id
                            )
                            FROM main_branches mb
                            WHERE tt.tenant_id = mb.tenant_id AND tt.branch_id IS NULL;
                        END IF;

                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'cashier_shifts') THEN
                            WITH main_branches AS (
                                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                FROM branches
                                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                            )
                            UPDATE cashier_shifts cs
                            SET branch_id = mb.main_branch_id
                            FROM main_branches mb
                            WHERE cs.tenant_id = mb.tenant_id AND cs.branch_id IS NULL;
                        END IF;
                    END $$;
                ");

                // Backfill stock_movements.branch_id separately while temporarily bypassing immutable trigger for NULL branch rows
                try
                {
                    ExecRaw(@"
                    DO $$
                    DECLARE
                        has_immutable_trigger BOOLEAN := FALSE;
                        has_unassigned_rows BOOLEAN := FALSE;
                    BEGIN
                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'stock_movements') THEN
                            SELECT EXISTS (SELECT 1 FROM stock_movements WHERE branch_id IS NULL AND tenant_id IS NOT NULL)
                            INTO has_unassigned_rows;

                            IF has_unassigned_rows THEN
                                SELECT EXISTS (
                                    SELECT 1 FROM pg_trigger
                                    WHERE tgname = 'trg_stock_movements_immutable'
                                      AND tgrelid = 'stock_movements'::regclass
                                      AND tgenabled <> 'D'
                                ) INTO has_immutable_trigger;

                                IF has_immutable_trigger THEN
                                    EXECUTE 'ALTER TABLE stock_movements DISABLE TRIGGER trg_stock_movements_immutable';
                                END IF;

                                WITH main_branches AS (
                                    SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                    FROM branches
                                    ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                                )
                                UPDATE stock_movements sm
                                SET branch_id = COALESCE(
                                    (SELECT w.branch_id FROM warehouses w WHERE w.id = COALESCE(sm.from_warehouse_id, sm.to_warehouse_id) LIMIT 1),
                                    mb.main_branch_id
                                )
                                FROM main_branches mb
                                WHERE sm.tenant_id = mb.tenant_id AND sm.branch_id IS NULL;

                                IF has_immutable_trigger THEN
                                    EXECUTE 'ALTER TABLE stock_movements ENABLE TRIGGER trg_stock_movements_immutable';
                                END IF;
                            END IF;
                        END IF;
                    END $$;
                ");
                }
                catch (Exception smEx)
                {
                    logger.LogWarning(smEx, "Stock movements branch_id backfill warning (non-fatal).");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Multi-branch always-run schema/backfill initialization failed.");
            }

            // Always ensure Store-Internal Stock vs Standalone Real Warehouses (branch_warehouse_links) + expense_vouchers.branch_id
            try
            {
                ExecRaw(@"
                    ALTER TABLE IF EXISTS warehouses
                        ADD COLUMN IF NOT EXISTS is_store_internal BOOLEAN NOT NULL DEFAULT FALSE,
                        ADD COLUMN IF NOT EXISTS owner_branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;

                    CREATE UNIQUE INDEX IF NOT EXISTS ux_warehouses_owner_branch_internal
                        ON warehouses (owner_branch_id)
                        WHERE is_store_internal = TRUE AND owner_branch_id IS NOT NULL;

                    CREATE INDEX IF NOT EXISTS ix_warehouses_tenant_internal
                        ON warehouses (tenant_id, is_store_internal, owner_branch_id);

                    ALTER TABLE IF EXISTS branches
                        ADD COLUMN IF NOT EXISTS allow_linked_warehouse_sales BOOLEAN NOT NULL DEFAULT FALSE;

                    CREATE TABLE IF NOT EXISTS branch_warehouse_links (
                        id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
                        tenant_id UUID NOT NULL REFERENCES tenants(id) ON DELETE RESTRICT,
                        branch_id UUID NOT NULL REFERENCES branches(id) ON DELETE RESTRICT,
                        warehouse_id UUID NOT NULL REFERENCES warehouses(id) ON DELETE RESTRICT,
                        created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                        CONSTRAINT uq_branch_warehouse_links_pair UNIQUE (branch_id, warehouse_id)
                    );
                    CREATE INDEX IF NOT EXISTS ix_branch_warehouse_links_tenant_branch
                        ON branch_warehouse_links (tenant_id, branch_id);
                    CREATE INDEX IF NOT EXISTS ix_branch_warehouse_links_tenant_warehouse
                        ON branch_warehouse_links (tenant_id, warehouse_id);

                    ALTER TABLE IF EXISTS expense_vouchers
                        ADD COLUMN IF NOT EXISTS branch_id UUID NULL REFERENCES branches(id) ON DELETE RESTRICT;
                    CREATE INDEX IF NOT EXISTS ix_expense_vouchers_tenant_branch_date
                        ON expense_vouchers (tenant_id, branch_id, voucher_date DESC);

                    UPDATE warehouses w
                    SET is_store_internal = TRUE,
                        owner_branch_id = b.id,
                        branch_id = b.id
                    FROM branches b
                    WHERE b.default_warehouse_id = w.id
                      AND w.tenant_id = b.tenant_id
                      AND UPPER(COALESCE(w.type, 'STORE')) = 'STORE'
                      AND w.owner_branch_id IS NULL
                      AND NOT EXISTS (
                          SELECT 1 FROM warehouses w2
                          WHERE w2.owner_branch_id = b.id AND w2.is_store_internal = TRUE
                      )
                      AND NOT EXISTS (
                          SELECT 1 FROM branches b2
                          WHERE b2.id <> b.id AND b2.default_warehouse_id = w.id
                      );

                    WITH branches_missing_internal AS (
                        SELECT b.id AS branch_id, b.tenant_id, b.code AS branch_code, b.name AS branch_name, b.address, b.city, b.phone
                        FROM branches b
                        WHERE b.tenant_id IS NOT NULL
                          AND NOT EXISTS (
                              SELECT 1 FROM warehouses w WHERE w.owner_branch_id = b.id AND w.is_store_internal = TRUE
                          )
                    ),
                    inserted_internal AS (
                        INSERT INTO warehouses (
                            id, tenant_id, branch_id, owner_branch_id, is_store_internal,
                            code, name, location, contact_phone, type, storage_type, is_active, created_at, updated_at
                        )
                        SELECT
                            gen_random_uuid(),
                            bmi.tenant_id,
                            bmi.branch_id,
                            bmi.branch_id,
                            TRUE,
                            'INT-' || bmi.branch_code,
                            'مخزون المحل — ' || bmi.branch_name,
                            COALESCE(bmi.address, bmi.city, bmi.branch_name),
                            bmi.phone,
                            'STORE',
                            'Standard',
                            TRUE,
                            NOW(),
                            NOW()
                        FROM branches_missing_internal bmi
                        ON CONFLICT DO NOTHING
                        RETURNING id, owner_branch_id
                    )
                    UPDATE branches b
                    SET default_warehouse_id = COALESCE(b.default_warehouse_id, ii.id)
                    FROM inserted_internal ii
                    WHERE b.id = ii.owner_branch_id
                      AND b.default_warehouse_id IS NULL;

                    INSERT INTO branch_warehouse_links (id, tenant_id, branch_id, warehouse_id, created_at_utc)
                    SELECT gen_random_uuid(), w.tenant_id, w.branch_id, w.id, NOW()
                    FROM warehouses w
                    WHERE w.tenant_id IS NOT NULL
                      AND w.branch_id IS NOT NULL
                      AND w.is_store_internal = FALSE
                    ON CONFLICT (branch_id, warehouse_id) DO NOTHING;

                    INSERT INTO branch_warehouse_links (id, tenant_id, branch_id, warehouse_id, created_at_utc)
                    SELECT gen_random_uuid(), b.tenant_id, b.id, b.default_warehouse_id, NOW()
                    FROM branches b
                    JOIN warehouses w ON w.id = b.default_warehouse_id
                    WHERE b.tenant_id IS NOT NULL
                      AND b.default_warehouse_id IS NOT NULL
                      AND w.is_store_internal = FALSE
                    ON CONFLICT (branch_id, warehouse_id) DO NOTHING;

                    DO $$
                    BEGIN
                        IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'expense_vouchers') THEN
                            WITH main_branches AS (
                                SELECT DISTINCT ON (tenant_id) tenant_id, id AS main_branch_id
                                FROM branches
                                ORDER BY tenant_id, is_main_branch DESC, created_at_utc ASC
                            )
                            UPDATE expense_vouchers ev
                            SET branch_id = COALESCE(
                                (SELECT cb.branch_id FROM cash_boxes cb WHERE cb.id = ev.cash_box_id LIMIT 1),
                                mb.main_branch_id
                            )
                            FROM main_branches mb
                            WHERE ev.tenant_id = mb.tenant_id AND ev.branch_id IS NULL;
                        END IF;
                    END $$;
                ");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Internal store stock and branch_warehouse_links startup DDL failed.");
            }

            // Always ensure categories.is_default protection and default "عام" category per tenant
            try
            {
                string[] catScriptPaths =
                {
                    Path.Combine(AppContext.BaseDirectory, "database", "scripts", "52_categories_default_protection.sql"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", "52_categories_default_protection.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", "52_categories_default_protection.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", "52_categories_default_protection.sql")
                };
                var catScriptPath = catScriptPaths.FirstOrDefault(File.Exists);
                if (catScriptPath != null)
                {
                    ExecRaw(File.ReadAllText(catScriptPath));
                }
                else
                {
                    ExecRaw(@"
                        ALTER TABLE IF EXISTS categories
                            ADD COLUMN IF NOT EXISTS is_default BOOLEAN NOT NULL DEFAULT FALSE;
                        CREATE UNIQUE INDEX IF NOT EXISTS ux_categories_tenant_default
                            ON categories (tenant_id)
                            WHERE is_default = TRUE;
                    ");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Categories default protection startup DDL failed.");
            }

            // Always ensure user_warehouses and commercial prep slip schema exist
            try
            {
                string[] prepScriptPaths =
                {
                    Path.Combine(AppContext.BaseDirectory, "database", "scripts", "53_staff_warehouse_scope_and_prep_slip.sql"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", "53_staff_warehouse_scope_and_prep_slip.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", "53_staff_warehouse_scope_and_prep_slip.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", "53_staff_warehouse_scope_and_prep_slip.sql")
                };
                var prepScriptPath = prepScriptPaths.FirstOrDefault(File.Exists);
                if (prepScriptPath != null)
                {
                    ExecRaw(File.ReadAllText(prepScriptPath));
                }
                else
                {
                    ExecRaw(@"
                        CREATE TABLE IF NOT EXISTS user_warehouses (
                            id UUID PRIMARY KEY,
                            tenant_id UUID NULL,
                            user_id UUID NOT NULL,
                            warehouse_id UUID NOT NULL,
                            created_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            CONSTRAINT uq_user_warehouses_user_wh UNIQUE (user_id, warehouse_id)
                        );
                        CREATE INDEX IF NOT EXISTS ix_user_warehouses_tenant_user
                            ON user_warehouses (tenant_id, user_id);
                        CREATE INDEX IF NOT EXISTS ix_user_warehouses_tenant_wh
                            ON user_warehouses (tenant_id, warehouse_id);
                        ALTER TABLE IF EXISTS sales_invoices
                            ADD COLUMN IF NOT EXISTS daily_prep_number INTEGER NULL,
                            ADD COLUMN IF NOT EXISTS prep_notes TEXT NULL;
                        CREATE TABLE IF NOT EXISTS branch_daily_prep_sequences (
                            id UUID PRIMARY KEY,
                            tenant_id UUID NULL,
                            branch_id UUID NOT NULL,
                            business_date DATE NOT NULL,
                            last_number INTEGER NOT NULL DEFAULT 0,
                            updated_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            CONSTRAINT uq_branch_daily_prep_seq UNIQUE (tenant_id, branch_id, business_date)
                        );
                        CREATE INDEX IF NOT EXISTS ix_branch_daily_prep_seq_lookup
                            ON branch_daily_prep_sequences (tenant_id, branch_id, business_date);
                    ");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Staff warehouse scope & prep slip startup DDL failed.");
            }

            // Always ensure warehouse_shelves table exists (runs regardless of DB init state)
            try
            {
                string[] wsScriptPaths2 =
                {
                    Path.Combine(AppContext.BaseDirectory, "database", "scripts", "22_warehouse_shelves.sql"),
                    Path.Combine(AppContext.BaseDirectory, "..", "database", "scripts", "22_warehouse_shelves.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "database", "scripts", "22_warehouse_shelves.sql"),
                    Path.Combine(Directory.GetCurrentDirectory(), "..", "database", "scripts", "22_warehouse_shelves.sql")
                };
                var wsScriptPath2 = wsScriptPaths2.FirstOrDefault(File.Exists);
                if (wsScriptPath2 != null)
                {
                    ExecRaw(File.ReadAllText(wsScriptPath2));
                }
                else
                {
                    // Fallback: inline SQL if script file not found (e.g. on Render.com after publish)
                    ExecRaw(@"
                        -- Fix warehouse_stock: add product_id, tenant_id, shelf_id columns
                        ALTER TABLE IF EXISTS warehouse_stock
                            ADD COLUMN IF NOT EXISTS product_id      UUID          NULL,
                            ADD COLUMN IF NOT EXISTS tenant_id       UUID          NULL,
                            ADD COLUMN IF NOT EXISTS shelf_id        UUID          NULL,
                            ADD COLUMN IF NOT EXISTS shelf_location  VARCHAR(100)  NULL,
                            ADD COLUMN IF NOT EXISTS last_counted_at TIMESTAMPTZ   NULL;

                        -- Backfill product_id from item_id
                        UPDATE warehouse_stock SET product_id = item_id
                            WHERE product_id IS NULL AND item_id IS NOT NULL;

                        -- Create warehouse_shelves table
                        CREATE TABLE IF NOT EXISTS warehouse_shelves (
                            id UUID PRIMARY KEY,
                            tenant_id UUID NULL,
                            warehouse_id UUID NOT NULL,
                            name VARCHAR(150) NOT NULL,
                            code VARCHAR(50) NULL,
                            notes TEXT NULL,
                            max_capacity INT NULL,
                            is_active BOOLEAN NOT NULL DEFAULT TRUE,
                            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            updated_at TIMESTAMPTZ NULL,
                            created_by VARCHAR(150) NULL
                        );

                        CREATE INDEX IF NOT EXISTS ix_warehouse_shelves_tenant_wh
                            ON warehouse_shelves (tenant_id, warehouse_id);
                    ");
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Warehouse shelves always-run DDL warning (non-fatal).");
            }

            // Backfill missing LOY- member codes, card tokens, and normalized phones for existing registered customers
            var loyaltyRewardsService = scope.ServiceProvider.GetRequiredService<ILoyaltyRewardsService>();
            loyaltyRewardsService.BackfillCustomerLoyaltyIdentifiersAsync().GetAwaiter().GetResult();

            // Non-destructive verification of users/tenants persistence + fresh dev DB default admin check
            try
            {
                var totalUsers = dbContext.Users.IgnoreQueryFilters().Count();
                var totalTenants = dbContext.Tenants.IgnoreQueryFilters().Count();
                logger.LogInformation("Database identity check: {UsersCount} users and {TenantsCount} tenants verified intact.", totalUsers, totalTenants);

                if (totalUsers == 0)
                {
                    var bootstrapPassword = Environment.GetEnvironmentVariable("PLATFORM_SUPERADMIN_PASSWORD")
                        ?? builder.Configuration["Platform:SuperAdminPassword"];

                    if (!string.IsNullOrWhiteSpace(bootstrapPassword))
                    {
                        var defaultAdmin = new ERP.Warehouse.Api.Models.User
                        {
                            Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
                            TenantId = null,
                            Username = "superadmin",
                            PasswordHash = ERP.Warehouse.Api.Services.PasswordHasher.Hash(bootstrapPassword),
                            FullName = "المدير العام للمنصة (SaaS Platform Owner)",
                            Email = "owner@zilox.cloud",
                            Phone = "+9647700000000",
                            Role = ERP.Warehouse.Api.Models.UserRole.PlatformSuperAdmin,
                            BranchId = "PLATFORM",
                            DefaultWarehouseId = "PLATFORM",
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };
                        dbContext.Users.Add(defaultAdmin);
                        dbContext.SaveChanges();
                        logger.LogInformation("Bootstrapped platform admin account from PLATFORM_SUPERADMIN_PASSWORD.");
                    }
                    else
                    {
                        logger.LogWarning("Database has 0 users and PLATFORM_SUPERADMIN_PASSWORD is not set. Platform admin was not seeded.");
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Non-destructive user seed/verification check warning.");
            }
        }
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Database schema check or auto-initialization skipped/encountered warning.");
    }
}

app.Run();

// Static Connection String Parser for Cloud URLs (e.g., Render postgres:// or postgresql://)
static string ParsePostgreSqlConnectionString(string connectionString)
{
    if (string.IsNullOrWhiteSpace(connectionString)) return connectionString;

    if (connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
        connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
    {
        try
        {
            var uri = new Uri(connectionString);
            var userInfo = uri.UserInfo.Split(':');
            var user = Uri.UnescapeDataString(userInfo[0]);
            var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "";
            var host = uri.Host;
            var port = uri.Port > 0 ? uri.Port : 5432;
            var database = uri.AbsolutePath.TrimStart('/');
            return $"Host={host};Port={port};Database={database};Username={user};Password={password};SSL Mode=Prefer;Trust Server Certificate=true;";
        }
        catch
        {
            return connectionString;
        }
    }
    return connectionString;
}
