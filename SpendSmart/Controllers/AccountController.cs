using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Infrastructure;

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

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return View(model);
        var input = model.UserNameOrEmail.Trim().ToLowerInvariant();
        // Username match wins; a username can equal another account's email, so never use SingleOrDefault here.
        var user = await _db.Users.FirstOrDefaultAsync(x => x.UserName.ToLower() == input)
                   ?? await _db.Users.FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == input);
        if (user is null ||
            _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError("", "Invalid username/email or password.");
            return View(model);
        }
        // Only reveal suspension after the correct password, so a stranger can't probe which accounts exist.
        if (user.IsSuspended)
        {
            ModelState.AddModelError("", "This account is suspended. Contact an administrator.");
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
        if (user is null) return await SignOutMissingUserAsync();
        return View(new ProfileViewModel { DisplayName = user.DisplayName, Email = user.Email });
    }

    [Microsoft.AspNetCore.Authorization.Authorize]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Profile(ProfileViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await CurrentUserAsync();
        if (user is null) return await SignOutMissingUserAsync();
        user.DisplayName = model.DisplayName.Trim();
        user.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant();
        await _db.SaveChangesAsync();
        await SignInUserAsync(user, true);
        TempData["Message"] = "Profile updated.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    public IActionResult ForgotPassword() => View();

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        // Same lookup as Login: a user who forgot their username can enter their email instead.
        // Username match wins; a username can equal another account's email.
        var input = model.UserNameOrEmail.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(x => x.UserName.ToLower() == input)
                   ?? await _db.Users.FirstOrDefaultAsync(x => x.Email != null && x.Email.ToLower() == input);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            ModelState.AddModelError("", "No account with a saved email was found for that username or email. If you only know your username, make sure an email is saved in your Profile.");
            return View(model);
        }

        // At most one code per minute (each code is valid for 10 minutes, so issued = expiry - 10 min).
        if (user.PasswordResetCodeExpiresAt is DateTime expires && expires.AddMinutes(-OtpLifetimeMinutes) > DateTime.UtcNow.AddSeconds(-OtpResendSeconds))
        {
            ModelState.AddModelError("", "A code was just sent. Please wait a minute before requesting another one.");
            return View(model);
        }

        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        user.PasswordResetCodeHash = HashSecret(code);
        user.PasswordResetCodeExpiresAt = DateTime.UtcNow.AddMinutes(OtpLifetimeMinutes);
        user.PasswordResetVerifiedAt = null;
        user.PasswordResetFailedAttempts = 0;
        await _db.SaveChangesAsync();
        try { await _emailSender.SendPasswordResetCodeAsync(user.Email, code); }
        catch (InvalidOperationException ex) { ModelState.AddModelError("", ex.Message); return View(model); }
        TempData["ResetUserName"] = user.UserName;
        TempData["ResetEmailHint"] = MaskEmail(user.Email);
        return RedirectToAction(nameof(VerifyOtp));
    }

    /// <summary>"alexander24@example.com" → "al*******24@example.com": enough to recognise, not enough to harvest.</summary>
    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "your saved email";
        var local = email[..at];
        var masked = local.Length <= 2
            ? local[0] + new string('*', local.Length - 1)
            : local[..2] + new string('*', Math.Max(1, local.Length - 4)) + (local.Length > 4 ? local[^2..] : "");
        return masked + email[at..];
    }

    [HttpGet]
    public IActionResult VerifyOtp() => View(new VerifyOtpViewModel { UserName = TempData["ResetUserName"]?.ToString() ?? "" });

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyOtp(VerifyOtpViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == model.UserName.Trim().ToLowerInvariant());
        var hash = HashSecret(model.Code.Trim());
        var codeIsActive = user?.PasswordResetCodeHash is not null && user.PasswordResetCodeExpiresAt >= DateTime.UtcNow;
        if (user is null || !codeIsActive || user.PasswordResetCodeHash != hash)
        {
            if (user is not null && codeIsActive)
            {
                // Brute-force protection: a 6-digit code is guessable without an attempt limit.
                user.PasswordResetFailedAttempts++;
                if (user.PasswordResetFailedAttempts >= MaxOtpAttempts)
                {
                    user.PasswordResetCodeHash = null;
                    user.PasswordResetCodeExpiresAt = null;
                }
                await _db.SaveChangesAsync();
                if (user.PasswordResetCodeHash is null)
                {
                    ModelState.AddModelError(nameof(model.Code), "Too many wrong codes. Request a new code.");
                    return View(model);
                }
            }
            ModelState.AddModelError(nameof(model.Code), "The code is invalid or expired.");
            return View(model);
        }

        // Issue a one-time token that only this browser receives (TempData is an encrypted cookie).
        // ChangePassword requires it, so nobody else can set the password during the 10-minute window.
        var resetToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        user.PasswordResetCodeHash = HashSecret(resetToken);
        user.PasswordResetFailedAttempts = 0;
        user.PasswordResetVerifiedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        TempData["ResetToken"] = resetToken;
        return RedirectToAction(nameof(ChangePassword), new { userName = user.UserName });
    }

    [HttpGet]
    public async Task<IActionResult> ChangePassword(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return RedirectToAction(nameof(ForgotPassword));
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == userName.Trim().ToLowerInvariant());
        var token = TempData.Peek("ResetToken") as string; // Peek: a page refresh keeps working
        if (user is null || !IsResetVerified(user) || token is null || user.PasswordResetCodeHash != HashSecret(token))
            return RedirectToAction(nameof(ForgotPassword));
        return View(new ChangePasswordViewModel { UserName = user.UserName, ResetToken = token });
    }

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);
        var user = await _db.Users.SingleOrDefaultAsync(x => x.UserName == model.UserName.Trim().ToLowerInvariant());
        if (!IsResetVerified(user) || string.IsNullOrEmpty(model.ResetToken) || user!.PasswordResetCodeHash != HashSecret(model.ResetToken))
        {
            ModelState.AddModelError("", "Your OTP verification has expired. Request a new code.");
            return View(model);
        }

        user.PasswordHash = _hasher.HashPassword(user, model.NewPassword);
        user.PasswordResetVerifiedAt = null;
        user.PasswordResetCodeExpiresAt = null;
        user.PasswordResetCodeHash = null;
        await _db.SaveChangesAsync();
        TempData["Message"] = "Password changed. You can now sign in.";
        return RedirectToAction(nameof(Login));
    }

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting("auth")]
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
            Role = UserRoles.User,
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

    // Returns null when the cookie's user no longer exists (deleted while still logged in).
    private async Task<AppUser?> CurrentUserAsync() =>
        User.GetUserId() is int id
            ? await _db.Users.SingleOrDefaultAsync(x => x.Id == id)
            : null;

    private async Task<IActionResult> SignOutMissingUserAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    private const int OtpLifetimeMinutes = 10;
    private const int OtpResendSeconds = 60;
    private const int MaxOtpAttempts = 5;

    private static string HashSecret(string value) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));

    private static bool IsResetVerified(AppUser? user) =>
        user?.PasswordResetVerifiedAt is not null &&
        user.PasswordResetVerifiedAt.Value.AddMinutes(10) >= DateTime.UtcNow;
}
