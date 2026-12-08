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
            options.UseSqlite(connectionString);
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
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<IGreetingService, GreetingService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<IRecurringService, RecurringService>();
builder.Services.AddSingleton<SpendSmart.Services.DemoDataStore>();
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
