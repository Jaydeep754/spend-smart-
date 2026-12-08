using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using SpendSmart.Data;
using SpendSmart.Middleware;
using SpendSmart.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
var databaseProvider = builder.Configuration["DatabaseProvider"] ?? "Sqlite";
var connectionString = builder.Configuration.GetConnectionString("SpendSmart")
    ?? throw new InvalidOperationException("ConnectionStrings:SpendSmart must be configured.");
builder.Services.AddDbContext<SpendSmartDbContext>(options =>
{
    switch (databaseProvider)
    {
        case "Sqlite":
            // A relative SQLite path is resolved against the project folder (not whatever folder the app was
            // started from), so the shared spendsmart.db committed in SpendSmart/ is always the one opened.
            var sqlite = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString);
            if (!string.IsNullOrEmpty(sqlite.DataSource) && sqlite.DataSource != ":memory:"
                && !Path.IsPathRooted(sqlite.DataSource))
                sqlite.DataSource = Path.Combine(builder.Environment.ContentRootPath, sqlite.DataSource);
            options.UseSqlite(sqlite.ToString());
            break;
        case "SqlServer":
            options.UseSqlServer(connectionString);
            break;
        default:
            throw new InvalidOperationException(
                $"Unsupported DatabaseProvider '{databaseProvider}'. Use 'Sqlite' or 'SqlServer'.");
    }
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // Login is not the only gate: an account suspended, deleted, or given a different role while signed in
        // is signed out on its next request, instead of keeping its old access until the sliding cookie expires.
        options.Events.OnValidatePrincipal = async context =>
        {
            var idClaim = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var roleClaim = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
            var db = context.HttpContext.RequestServices.GetRequiredService<SpendSmartDbContext>();
            var allowed = int.TryParse(idClaim, out var userId)
                && await db.Users.AnyAsync(u => u.Id == userId && !u.IsSuspended && u.Role == roleClaim);
            if (!allowed)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();
// Brute-force protection for login / register / password-reset forms: 10 POSTs per minute per IP.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddScoped<IGreetingService, GreetingService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<IRecurringService, RecurringService>();
builder.Services.AddSingleton<SpendSmart.Services.DemoDataStore>();
builder.Services.AddSingleton<AccountLockRegistry>();
builder.Services.AddScoped<IBalanceService, BalanceService>();
builder.Services.AddScoped<IBalanceCorrectionService, BalanceCorrectionService>();
builder.Services.AddHostedService<RecurringTransactionProcessor>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    try
    {
        await DatabaseSeeder.SeedAsync(scope.ServiceProvider);
    }
    catch (SqlException ex)
    {
        throw new InvalidOperationException(
            "SpendSmart could not connect to SQL Server. Start the SQL Server service and verify ConnectionStrings__SpendSmart.", ex);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/Error", "?code={0}");
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "recurringAlias",
    pattern: "Recurring/{action=Index}/{id?}",
    defaults: new { controller = "RecurringTransactions" });
app.MapControllerRoute(
    name: "monthlyReport",
    pattern: "reports/{year:int}/{month:int}",
    defaults: new { controller = "Reports", action = "Monthly" });
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
