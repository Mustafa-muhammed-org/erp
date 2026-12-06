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
builder.Services.AddScoped<IInventoryCostService, InventoryCostService>();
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
builder.Services.AddScoped<IRepairService, RepairService>();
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

// Database schema: applied from the scripts embedded in this assembly before the API serves
// anything (Data/SchemaScriptRunner.cs). Any failure stops startup.
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    try
    {
        logger.LogInformation("Verifying PostgreSQL database schema connectivity...");
        if (!dbContext.Database.CanConnect())
        {
            throw new InvalidOperationException("Cannot connect to PostgreSQL, so the database schema could not be verified or applied.");
        }

        SchemaScriptRunner.Apply(connectionString, logger);

        // Backfill missing LOY- member codes, card tokens, and normalized phones for existing registered customers
        var loyaltyRewardsService = scope.ServiceProvider.GetRequiredService<ILoyaltyRewardsService>();
        loyaltyRewardsService.BackfillCustomerLoyaltyIdentifiersAsync().GetAwaiter().GetResult();
    }
    catch (Exception ex)
    {
        logger.LogCritical(ex, "Database schema initialization failed. The API does not start on an unknown or incomplete schema.");
        throw;
    }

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

// Lets the integration tests (backend.IntegrationTests) start this API in-process with WebApplicationFactory.
public partial class Program { }
