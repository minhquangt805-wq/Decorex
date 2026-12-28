using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// Fail-closed startup guard: blocks simulation adapters & dev seeds in Production
ProductionSafetyGuard.EnforceOrThrow(builder.Environment, builder.Configuration);

// Database (PostgreSQL 16 + EF Core 10)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

// ASP.NET Core Identity
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "decorex.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction() ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.Events.OnValidatePrincipal = async ctx =>
    {
        // A-P0-11: Fail-closed per-request Cookie validation (mandatory sid + SecurityStamp + active UserSession)
        var userId = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var tokenStamp = ctx.Principal?.FindFirstValue("security_stamp");
        var sidRaw = ctx.Principal?.FindFirstValue("sid");
        if (string.IsNullOrWhiteSpace(userId) ||
            string.IsNullOrWhiteSpace(tokenStamp) ||
            string.IsNullOrWhiteSpace(sidRaw) ||
            !Guid.TryParse(sidRaw, out var sid))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        var userManager = ctx.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !string.Equals(user.SecurityStamp, tokenStamp, StringComparison.Ordinal))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var sessionActive = await db.UserSessions.AnyAsync(
            s => s.Id == sid && s.UserId == userId && !s.IsRevoked && s.ExpiresAtUtc > DateTimeOffset.UtcNow);
        if (!sessionActive)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
    options.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

// Dual Authentication Scheme: JWT Bearer (for Next.js / Swagger / Tests) + Identity Cookie fallback
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
{
    jwtOptions.SigningKey = "dev-only-jwt-signing-key-replace-in-production-32chars!";
}

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = "SmartScheme";
        options.DefaultChallengeScheme = "SmartScheme";
    })
    .AddPolicyScheme("SmartScheme", "JWT Bearer or Identity Cookie", options =>
    {
        options.ForwardDefaultSelector = context =>
        {
            var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return JwtBearerDefaults.AuthenticationScheme;
            }
            if (context.Request.Path.StartsWithSegments("/hubs") && context.Request.Query.ContainsKey("access_token"))
            {
                return JwtBearerDefaults.AuthenticationScheme;
            }
            return IdentityConstants.ApplicationScheme;
        };
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                // A-P0-11: Fail-closed JWT validation — userId, security_stamp, and sid are ALL mandatory
                var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var tokenStamp = context.Principal?.FindFirstValue("security_stamp");
                var sidRaw = context.Principal?.FindFirstValue("sid");
                if (string.IsNullOrWhiteSpace(userId) ||
                    string.IsNullOrWhiteSpace(tokenStamp) ||
                    string.IsNullOrWhiteSpace(sidRaw) ||
                    !Guid.TryParse(sidRaw, out var sid))
                {
                    context.Fail("Missing required session claims (sub, security_stamp, sid).");
                    return;
                }
                var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await userManager.FindByIdAsync(userId);
                if (user is null || !user.IsActive || !string.Equals(user.SecurityStamp, tokenStamp, StringComparison.Ordinal))
                {
                    context.Fail("Session has been revoked or account is inactive.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var sessionActive = await db.UserSessions.AnyAsync(
                    s => s.Id == sid && s.UserId == userId && !s.IsRevoked && s.ExpiresAtUtc > DateTimeOffset.UtcNow);
                if (!sessionActive)
                {
                    context.Fail("Device session has been revoked or expired.");
                }
            }
        };
    });

// Strict ADR-08 Authorization Policies (ZERO role inheritance between Owner and Seller)
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AppPolicies.OwnerOnly, p => p.RequireRole(AppRoles.Owner));
    options.AddPolicy(AppPolicies.SellerOnly, p => p.RequireRole(AppRoles.Seller));
    options.AddPolicy(AppPolicies.CustomerOnly, p => p.RequireRole(AppRoles.Customer));
    options.AddPolicy(AppPolicies.OwnerOrSeller, p => p.RequireRole(AppRoles.Owner, AppRoles.Seller));
    options.AddPolicy(AppPolicies.SellerOrCustomer, p => p.RequireRole(AppRoles.Seller, AppRoles.Customer));
    options.AddPolicy(AppPolicies.AuthenticatedUser, p => p.RequireAuthenticatedUser());
});

// CORS for decoupled Next.js frontend
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:3000", "http://127.0.0.1:3000" };
if (builder.Environment.IsProduction())
{
    var hosts = builder.Configuration["AllowedHosts"];
    if (string.IsNullOrWhiteSpace(hosts) || hosts.Split(';', StringSplitOptions.RemoveEmptyEntries).Any(h => h.Contains('*') || string.IsNullOrWhiteSpace(h)))
        throw new InvalidOperationException("FATAL: Production AllowedHosts must specify exact trusted hostnames.");
    if (allowedOrigins.Length == 0 || allowedOrigins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.AbsolutePath != "/" || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment) || !string.IsNullOrEmpty(u.UserInfo)))
        throw new InvalidOperationException("FATAL: Production CORS must specify explicit HTTPS origins.");
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);
    });
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendCors", policy =>
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

// Controllers, ProblemDetails, JSON Enum strings & Fail-Closed Cookie CSRF
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "decorex.csrf.secret";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction() ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// OpenAPI + Swagger UI
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Decorex Handmade Wool Commerce API",
        Version = "v1",
        Description = "ASP.NET Core Web API (.NET 10) Modular Monolith Backend Foundation for decoupled Next.js/React/TypeScript frontend integration. Test adapters are active in Development only."
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT token returned by POST /api/v1/auth/login"
    });
});

// SignalR realtime contracts & ASP.NET Core Data Protection (for MFA secret encryption at rest)
var protection = builder.Services.AddDataProtection();
if (builder.Environment.IsProduction())
{
    static string PersistentDirectory(IConfiguration config, string key)
    {
        var path = config[key];
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            throw new InvalidOperationException($"FATAL: {key} must refer to a provisioned absolute persistent directory.");
        return Path.GetFullPath(path);
    }
    var keyDirectory = PersistentDirectory(builder.Configuration, "DataProtection:KeyDirectory");
    _ = PersistentDirectory(builder.Configuration, "Storage:MediaRoot");
    var certPath = builder.Configuration["DataProtection:CertificatePath"];
    if (string.IsNullOrWhiteSpace(certPath) || !Path.IsPathFullyQualified(certPath) || !File.Exists(certPath))
        throw new InvalidOperationException("FATAL: Provision a protected data-protection certificate before Production.");
    X509Certificate2 cert;
    try { cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, builder.Configuration["DataProtection:CertificatePassword"], OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet); }
    catch (System.Security.Cryptography.CryptographicException)
    { throw new InvalidOperationException("FATAL: Production data-protection certificate could not be opened."); }
    if (!cert.HasPrivateKey || cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
        throw new InvalidOperationException("FATAL: Production data-protection certificate must have a private key and be valid.");
    protection.SetApplicationName("Decorex.Production")
        .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory))
        .ProtectKeysWithCertificate(cert);
}

builder.Services.AddSingleton<ActiveHubConnectionRegistry>();
builder.Services.AddSignalR();

// Health Checks (/health/live and /health/ready)
builder.Services.AddHealthChecks()
    .AddNpgSql(connectionString, name: "postgresql", tags: new[] { "ready" });

// External Provider Adapters (dynamic mode selection; LocalSimulation blocked in Production)
builder.Services.Configure<ProviderOptions>(builder.Configuration.GetSection(ProviderOptions.SectionName));
builder.Services.Configure<LiveProviderSettings>(builder.Configuration.GetSection("LiveProviders"));
builder.Services.AddSingleton<SimulationFaultInjector>();
builder.Services.AddSingleton<ExternalSimulatorStore>();
builder.Services.AddHttpClient<GhnShippingAdapter>();
builder.Services.AddHttpClient<OpenAiCompatibleFreeAiAdapter>();
builder.Services.Configure<SePayPollingOptions>(builder.Configuration.GetSection(SePayPollingOptions.SectionName));
builder.Services.AddHttpClient<SePayReadOnlyTransactionPoller>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ISePayTransactionPoller>(sp => sp.GetRequiredService<SePayReadOnlyTransactionPoller>());
builder.Services.Configure<CloudflareWorkersAiOptions>(builder.Configuration.GetSection(CloudflareWorkersAiOptions.SectionName));
builder.Services.AddScoped<ICloudflareAiBudgetStore, PostgresCloudflareAiBudgetStore>();
builder.Services.AddHttpClient<CloudflareWorkersAiFreeAdapter>()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

var paymentMode = builder.Configuration["Providers:PaymentMode"] ?? "LocalSimulation";
if (string.Equals(paymentMode, "SePay", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IPaymentProvider, SePayPaymentAdapter>();
else
    builder.Services.AddScoped<IPaymentProvider, LocalSimulationPaymentAdapter>();

var shippingMode = builder.Configuration["Providers:ShippingMode"] ?? "LocalSimulation";
if (string.Equals(shippingMode, "Ghn", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IShippingProvider, GhnShippingAdapter>();
else if (string.Equals(shippingMode, "Disabled", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IShippingProvider, DisabledShippingAdapter>();
else
    builder.Services.AddScoped<IShippingProvider, LocalSimulationGhnAdapter>();

var emailMode = builder.Configuration["Providers:EmailMode"] ?? "LocalSimulation";
if (string.Equals(emailMode, "Smtp", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IEmailSender, SmtpEmailAdapter>();
else
    builder.Services.AddSingleton<IEmailSender, LocalSimulationEmailAdapter>();

var aiMode = builder.Configuration["Providers:AiMode"] ?? "LocalSimulation";
if (string.Equals(aiMode, CloudflareWorkersAiFreeAdapter.Mode, StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IAiProvider>(sp => sp.GetRequiredService<CloudflareWorkersAiFreeAdapter>());
else if (string.Equals(aiMode, "OpenAiCompatibleFree", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IAiProvider, OpenAiCompatibleFreeAiAdapter>();
else if (string.Equals(aiMode, "Disabled", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddScoped<IAiProvider, DisabledAiAdapter>();
else
    builder.Services.AddScoped<IAiProvider, LocalSimulationReadOnlyAiAdapter>();

// Rate Limiting (auth, webhooks, AI)
var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 60);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth-limit", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("webhook-limit", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("ai-limit", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Application Services & Operational Background Worker
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<IdentityAndStoreService>();
builder.Services.AddScoped<CatalogAndCustomService>();
builder.Services.AddScoped<CheckoutPaymentShippingService>();
builder.Services.AddScoped<EngagementAndSupportService>();
builder.Services.AddScoped<OperationalMaintenanceService>();
builder.Services.AddScoped<FrontendCompletionService>();
builder.Services.AddScoped<SupportChatService>();
builder.Services.AddScoped<Cluster6ExchangeReviewService>();
builder.Services.AddScoped<LoyaltyLeaderboardService>();
builder.Services.AddHostedService<OperationalBackgroundWorker>();

var app = builder.Build();

if (app.Environment.IsProduction())
{
    app.UseForwardedHeaders();
    app.UseHsts();
}
app.UseExceptionHandler();

if (!app.Environment.IsProduction() && (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled")))
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "Decorex Commerce API v1");
        c.RoutePrefix = "swagger";
    });
}

app.UseCors("FrontendCors");
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true || context.Request.Path.StartsWithSegments("/api/v1/auth"))
        context.Response.OnStarting(() => { context.Response.Headers.CacheControl = "no-store"; return Task.CompletedTask; });
    await next();
});

// P0 #4: Fail-closed CSRF validation for Cookie-authenticated mutating requests (POST/PUT/PATCH/DELETE)
app.Use(async (context, next) =>
{
    var method = context.Request.Method;
    var isMutating = HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);
    var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
    var isBearer = !string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    if (isMutating && !isBearer && context.User.Identity?.IsAuthenticated == true)
    {
        var antiforgery = context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (Microsoft.AspNetCore.Antiforgery.AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
            {
                Type = "https://decorex.local/errors/csrf-token-invalid",
                Title = "CSRF_TOKEN_INVALID",
                Status = StatusCodes.Status403Forbidden,
                Detail = "Missing or invalid X-CSRF-TOKEN header for cookie-authenticated mutating request."
            });
            return;
        }
    }

    await next();
});

app.UseAuthorization();

app.MapControllers();
app.MapHub<CommerceHub>("/hubs/commerce");

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

// Always-safe bootstrap (migrations, roles, Vietnam reference localities, initial Owner if configured)
if (app.Configuration.GetValue("Bootstrap:AutoMigrate", true))
{
    await CoreBootstrapSeeder.InitializeAsync(app.Services, app.Configuration);
}

// Reproducible dev sample data ONLY in non-Production when DevSeed:Enabled=true
if (!app.Environment.IsProduction() && app.Configuration.GetValue("DevSeed:Enabled", true))
{
    await DevelopmentDataSeeder.SeedAsync(app.Services, app.Environment, app.Configuration);
}

app.Run();

public partial class Program { }
