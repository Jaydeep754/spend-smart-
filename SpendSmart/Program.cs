using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using SpendSmart.Data;
using SpendSmart.Middleware;
using SpendSmart.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<SpendSmartDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("SpendSmart")));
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
            "SpendSmart could not connect to SQL Server. Install SQL Server Express/LocalDB, start the SQL Server service, or set ConnectionStrings__SpendSmart before running the app. " +
            "Current default: (localdb)\\MSSQLLocalDB.", ex);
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
