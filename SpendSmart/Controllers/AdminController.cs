using System.Net.Mail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

[Authorize(Roles = UserRoles.Admin)]
public sealed class AdminController : Controller
{
    private readonly SpendSmartDbContext _db;
    private readonly IEmailSender _emailSender;

    public AdminController(SpendSmartDbContext db, IEmailSender emailSender)
    {
        _db = db;
        _emailSender = emailSender;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var users = await _db.Users
            .OrderBy(x => x.IsSuspended).ThenBy(x => x.DisplayName)
            .Select(x => new AdminUserRowViewModel
            {
                Id = x.Id,
                UserName = x.UserName,
                DisplayName = x.DisplayName,
                Role = x.Role,
                Email = x.Email,
                IsSuspended = x.IsSuspended,
                TransactionCount = x.Transactions.Count
            })
            .ToListAsync();

        var tickets = await _db.SupportTickets
            .Include(x => x.User)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

        var unseenCount = tickets.Count(x => !x.IsSeenByAdmin);

        var auditLogs = await _db.AdminAuditLogs
            .Include(x => x.AdminUser)
            .OrderByDescending(x => x.Timestamp)
            .Take(10)
            .ToListAsync();

        return View(new AdminDashboardViewModel
        {
            TotalUsers = users.Count,
            ActiveUsers = users.Count(x => !x.IsSuspended),
            NewUsersThisMonth = await _db.Users.CountAsync(x => x.CreatedAt >= monthStart),
            SuspendedAccounts = users.Count(x => x.IsSuspended),
            TotalTransactions = await _db.Transactions.CountAsync(),
            Users = users,
            TotalTickets = tickets.Count,
            UnseenTicketsCount = unseenCount,
            RecentTickets = tickets,
            RecentAuditLogs = auditLogs
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSuspension(int id)
    {
        var adminId = (User.GetUserId() ?? 0);
        if (id == adminId)
        {
            TempData["AdminError"] = "You cannot suspend your own account.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == id);
        if (user is null) return NotFound();
        if (!user.IsSuspended && user.Role == UserRoles.Admin)
        {
            TempData["AdminError"] = $"'{user.UserName}' is an administrator. Change their role to User before suspending them.";
            return RedirectToAction(nameof(Index));
        }
        user.IsSuspended = !user.IsSuspended;

        _db.AdminAuditLogs.Add(new AdminAuditLog
        {
            AdminUserId = adminId,
            ActionType = "UserSuspensionToggled",
            TargetUserId = user.Id,
            Description = $"Admin changed suspension status for '{user.UserName}' to {(user.IsSuspended ? "Suspended" : "Active")}."
        });

        await _db.SaveChangesAsync();
        TempData["AdminMessage"] = user.IsSuspended ? $"Account for '{user.UserName}' has been suspended." : $"Account for '{user.UserName}' has been reactivated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeRole(int id)
    {
        var adminId = User.GetUserId() ?? 0;
        if (id == adminId)
        {
            TempData["AdminError"] = "You cannot change your own role.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == id);
        if (user is null) return NotFound();

        if (user.Role != UserRoles.Admin && user.IsSuspended)
        {
            TempData["AdminError"] = $"Reactivate '{user.UserName}' before making them an administrator.";
            return RedirectToAction(nameof(Index));
        }
        if (user.Role == UserRoles.Admin &&
            await _db.Users.CountAsync(x => x.Role == UserRoles.Admin && !x.IsSuspended) <= 1)
        {
            TempData["AdminError"] = "There must always be at least one active administrator.";
            return RedirectToAction(nameof(Index));
        }

        var previousRole = user.Role;
        user.Role = previousRole == UserRoles.Admin ? UserRoles.User : UserRoles.Admin;

        _db.AdminAuditLogs.Add(new AdminAuditLog
        {
            AdminUserId = adminId,
            ActionType = "UserRoleChanged",
            TargetUserId = user.Id,
            Description = $"Admin changed role of '{user.UserName}' from {previousRole} to {user.Role}."
        });

        await _db.SaveChangesAsync();
        TempData["AdminMessage"] = user.Role == UserRoles.Admin
            ? $"'{user.UserName}' is now an administrator."
            : $"'{user.UserName}' is now a regular user.";
        return RedirectToAction(nameof(Index));
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "…";

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendEmail(AdminEmailViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["AdminError"] = "Enter a subject and message before sending.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == model.UserId);
        if (user is null) return NotFound();
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            TempData["AdminError"] = $"{user.DisplayName} does not have an email address saved.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await _emailSender.SendMessageAsync(user.Email, model.Subject.Trim(), model.Message.Trim());
        }
        catch (InvalidOperationException ex)
        {
            TempData["AdminError"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
        catch (SmtpException)
        {
            TempData["AdminError"] = "The email could not be sent. Check the SMTP settings and try again.";
            return RedirectToAction(nameof(Index));
        }

        _db.AdminAuditLogs.Add(new AdminAuditLog
        {
            AdminUserId = User.GetUserId() ?? 0,
            ActionType = "UserEmailed",
            TargetUserId = user.Id,
            Description = $"Admin emailed '{user.UserName}' with subject \"{Truncate(model.Subject.Trim(), 200)}\"."
        });
        await _db.SaveChangesAsync();

        TempData["AdminMessage"] = $"Message sent to {user.DisplayName}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkTicketSeen(int id)
    {
        var ticket = await _db.SupportTickets.SingleOrDefaultAsync(x => x.Id == id);
        if (ticket is not null && !ticket.IsSeenByAdmin)
        {
            ticket.IsSeenByAdmin = true;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index));
    }

}
