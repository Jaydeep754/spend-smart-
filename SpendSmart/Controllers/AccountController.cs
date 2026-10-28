using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Controllers;

public sealed class AccountController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly SpendSmart.Services.IEmailSender _emailSender;

    public AccountController(SpendSmartDbContext db, SpendSmart.Services.IEmailSender emailSender) { _db = db; _emailSender = emailSender; }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null) =>
        User.Identity?.IsAuthenticated == true
            ? RedirectToAction("Index", "Dashboard")
            : View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return View(model);
        var input = model.UserNameOrEmail.Trim().ToLowerInvariant();
        var user = await _db.Users.SingleOrDefaultAsync(x =>
            x.UserName.ToLower() == input || (x.Email != null && x.Email.ToLower() == input));
        if (user is null || user.IsSuspended ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", user?.IsSuspended == true
                ? "This account is suspended. Contact an administrator."
                : "Invalid username/email or password.");
            return View(model);
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("UserName", user.UserName)
        };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = model.RememberMe });

        return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction("Index", "Dashboard");
    }

    [HttpGet]
    public IActionResult Register() =>
        User.Identity?.IsAuthenticated == true ? RedirectToAction("Index", "Dashboard") : View();

    [Microsoft.AspNetCore.Authorization.Authorize]
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var user = await CurrentUserAsync();
        return View(new ProfileViewModel { DisplayName = user.DisplayName, Email = user.Email });
    }

    [Microsoft.AspNetCore.Authorization.Authorize]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile(ProfileViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await CurrentUserAsync();
        user.DisplayName = model.DisplayName.Trim();
        user.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant();
        await _db.SaveChangesAsync();
        await SignInUserAsync(user, true);
        TempData["Message"] = "Profile updated.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == model.UserName.Trim().ToLowerInvariant());
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
        ModelState.AddModelError("", "No account with a saved email was found. Ask the user to add an email in Profile first.");
        return View(model);
        }

        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        user.PasswordResetCodeHash = Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code)));
        user.PasswordResetCodeExpiresAt = DateTime.UtcNow.AddMinutes(10);
        user.PasswordResetVerifiedAt = null;
        await _db.SaveChangesAsync();
        try { await _emailSender.SendPasswordResetCodeAsync(user.Email, code); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("", ex.Message); return View(model); }
        TempData["ResetUserName"] = user.UserName;
        return RedirectToAction(nameof(VerifyOtp));
    }

    [HttpGet]
    public IActionResult VerifyOtp() => View(new VerifyOtpViewModel { UserName = TempData["ResetUserName"]?.ToString() ?? "" });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyOtp(VerifyOtpViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == model.UserName.Trim().ToLowerInvariant());
        var hash = Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(model.Code.Trim())));
        if (user is null || user.PasswordResetCodeExpiresAt < DateTime.UtcNow || user.PasswordResetCodeHash != hash)
        {
        ModelState.AddModelError(nameof(model.Code), "The code is invalid or expired.");
        return View(model);
        }
        user.PasswordResetCodeHash = null;
        user.PasswordResetVerifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(ChangePassword), new { userName = user.UserName });
    }

    [HttpGet]
    public async Task<IActionResult> ChangePassword(string userName)
    {
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == userName.Trim().ToLowerInvariant());
        if (user is null || !IsResetVerified(user)) return RedirectToAction(nameof(ForgotPassword));
        return View(new ChangePasswordViewModel { UserName = user.UserName });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == model.UserName.Trim().ToLowerInvariant());
        if (!IsResetVerified(user))
        {
            ModelState.AddModelError("", "Your OTP verification has expired. Request a new code.");
            return View(model);
        }

        user!.PasswordHash = _hasher.HashPassword(user, model.NewPassword);
        user.PasswordResetVerifiedAt = null;
        user.PasswordResetCodeExpiresAt = null;
        await _db.SaveChangesAsync();
        TempData["Message"] = "Password changed. You can now sign in.";
        return RedirectToAction(nameof(Login));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var username = model.UserName.Trim().ToLowerInvariant();
        var email = model.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(x => x.UserName.ToLower() == username))
        {
            ModelState.AddModelError(nameof(model.UserName), "This username is already taken. Please choose another.");
        }

        if (await _db.Users.AnyAsync(x => x.Email != null && x.Email.ToLower() == email))
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email address already exists.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = new AppUser
        {
            UserName = username,
            Email = email,
            DisplayName = model.UserName.Trim(),
            Role = "User",
            CreatedAt = DateTime.UtcNow,
            IsSuspended = false
        };
        user.PasswordHash = _hasher.HashPassword(user, model.Password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        await SignInUserAsync(user, false);
        return RedirectToAction("Index", "Dashboard");
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    public IActionResult AccessDenied() => View();

    private Task SignInUserAsync(AppUser user, bool isPersistent) =>
        HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.DisplayName),
                new Claim(ClaimTypes.Role, user.Role),
                new Claim(ClaimTypes.Email, user.Email ?? ""),
                new Claim("UserName", user.UserName)
            }, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties { IsPersistent = isPersistent });

    private Task<AppUser> CurrentUserAsync() =>
        _db.Users.SingleAsync(x => x.Id == int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!));

    private static bool IsResetVerified(AppUser? user) =>
        user?.PasswordResetVerifiedAt is not null &&
        user.PasswordResetVerifiedAt.Value.AddMinutes(10) >= DateTime.UtcNow;
}
