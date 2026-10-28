using System.Net.Mail;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Services;

namespace SpendSmart.Controllers;

[Authorize(Roles = "Admin")]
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
            RecentTickets = tickets
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSuspension(int id)
    {
        if (id == CurrentUserId())
        {
            TempData["AdminError"] = "You cannot suspend your own account.";
            return RedirectToAction(nameof(Index));
        }

        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == id);
        if (user is null) return NotFound();
        user.IsSuspended = !user.IsSuspended;
        await _db.SaveChangesAsync();
        TempData["AdminMessage"] = user.IsSuspended ? "Account suspended." : "Account reactivated.";
        return RedirectToAction(nameof(Index));
    }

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

    private int CurrentUserId()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        return claim != null && int.TryParse(claim.Value, out var id) ? id : 0;
    }
}
