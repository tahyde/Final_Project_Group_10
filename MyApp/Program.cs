using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Anthropic;
using Microsoft.Extensions.FileProviders;
using MyApp.Auth;
using MyApp.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<StaffSeedOptions>(builder.Configuration.GetSection("Staff"));
builder.Services.AddSingleton<SqlDatabase>();   // SQL Server; connection string comes from user-secrets
builder.Services.AddSingleton<StaffStore>();
builder.Services.AddSingleton<HotelStore>();

// AI concierge (Claude). The key lives in user-secrets ("Anthropic:ApiKey"), never in the repo.
// Without a key the site still works; the chat box just shows the front-desk number.
var anthropicKey = builder.Configuration["Anthropic:ApiKey"];
if (!string.IsNullOrWhiteSpace(anthropicKey))
{
    builder.Services.AddSingleton(new AnthropicClient { ApiKey = anthropicKey });
}

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ===== STAFF SECURITY GATE =====
// Staff log in through POST /api/auth/login, which issues this cookie. Every
// staff-only API action is marked [Authorize]; requests without a valid cookie
// get 401 and no data. Guests never receive this cookie, so admin.html shows
// them only the login form.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ernestine.staff";
        options.Cookie.HttpOnly = true;                    // page scripts can't read it
        options.Cookie.SameSite = SameSiteMode.Strict;     // not sent from other sites
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;                   // HTTPS-only when deployed
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;

        // This is an API: answer 401/403 instead of redirecting to a login URL.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };

        // Kill old sessions after a username/password change.
        options.Events.OnValidatePrincipal = async context =>
        {
            var staff = context.HttpContext.RequestServices.GetRequiredService<StaffStore>();
            var username = context.Principal?.Identity?.Name;
            var stamp = context.Principal?.FindFirstValue(StaffStore.SecurityStampClaim);
            if (username is null || !staff.IsCurrent(username, stamp))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();

// Slow down password guessing and confirmation-number guessing.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(RateLimitPolicies.Login, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy(RateLimitPolicies.Guest, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    // Each concierge message costs money (Claude API), so cap it per visitor.
    options.AddPolicy(RateLimitPolicies.Concierge, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// Connect to the database now (creating/seeding tables if needed), so a bad
// connection string fails at startup instead of on a guest's first click.
app.Services.GetRequiredService<HotelStore>();
app.Services.GetRequiredService<StaffStore>();

// The front end lives in the repo root, one folder above this project. Only
// the two pages and resources/ are served, never the rest of the repo
// (appsettings, source code, notes).
var siteRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, ".."));
var indexPage = Path.Combine(siteRoot, "Index.html");
var adminPage = Path.Combine(siteRoot, "admin.html");

// Browsers must re-check every page/script/stylesheet before reusing a saved copy
// ("no-cache" still allows a quick "not modified" reply). Without this, a browser
// can pair a new Index.html with an old index.js after an update, so new buttons
// silently do nothing, which is bad during client demos.
app.Use((context, next) =>
{
    context.Response.Headers.CacheControl = "no-cache";
    return next();
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(siteRoot, "resources")),
    RequestPath = "/resources",
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/", () => Results.File(indexPage, "text/html"));
app.MapGet("/Index.html", () => Results.File(indexPage, "text/html"));
app.MapGet("/admin.html", () => Results.File(adminPage, "text/html"));

app.Run();

public static class RateLimitPolicies
{
    public const string Login = "login";
    public const string Guest = "guest";
    public const string Concierge = "concierge";
}
