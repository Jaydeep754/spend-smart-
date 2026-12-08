using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;
using SpendSmart.Infrastructure;

namespace SpendSmart.Controllers;

public class HelpCenterController : Controller
{
    private readonly SpendSmartDbContext _db;

    public HelpCenterController(SpendSmartDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(string? status = null)
    {
        ViewData["Title"] = "Help Center & Support";

        if (User.Identity?.IsAuthenticated != true)
        {
            return View(new HelpCenterIndexViewModel
            {
                IsAuthenticated = false,
                IsAdmin = false,
                Tickets = []
            });
        }

        var currentUserId = (User.GetUserId() ?? 0);
        var isAdmin = User.IsInRole(UserRoles.Admin);

        if (isAdmin)
        {
            var query = _db.SupportTickets
                .Include(x => x.User)
                .Include(x => x.ResolvedByAdmin)
                .AsQueryable();

            var allTickets = await query.ToListAsync();
            var totalTickets = allTickets.Count;
            var openTickets = allTickets.Count(x => x.Status == TicketStatuses.Open);
            var inProgressTickets = allTickets.Count(x => x.Status == TicketStatuses.InProgress);
            var resolvedTickets = allTickets.Count(x => x.Status is TicketStatuses.Resolved or TicketStatuses.Closed);

            if (!string.IsNullOrWhiteSpace(status) && status != "All")
            {
                query = query.Where(x => x.Status == status);
            }

            var filteredTickets = await query
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return View(new HelpCenterIndexViewModel
            {
                IsAuthenticated = true,
                IsAdmin = true,
                Tickets = filteredTickets,
                TotalTickets = totalTickets,
                OpenTickets = openTickets,
                InProgressTickets = inProgressTickets,
                ResolvedTickets = resolvedTickets,
                SelectedStatusFilter = status ?? "All"
            });
        }
        else
        {
            var userTickets = await _db.SupportTickets
                .Include(x => x.ResolvedByAdmin)
                .Where(x => x.UserId == currentUserId)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return View(new HelpCenterIndexViewModel
            {
                IsAuthenticated = true,
                IsAdmin = false,
                Tickets = userTickets
            });
        }
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize]
    public async Task<IActionResult> Create(CreateTicketViewModel? model, [Bind(Prefix = "NewTicket")] CreateTicketViewModel? newTicket)
    {
        // Bind model regardless of form input prefix
        var ticketData = new CreateTicketViewModel
        {
            Subject = !string.IsNullOrWhiteSpace(newTicket?.Subject) ? newTicket.Subject : model?.Subject ?? "",
            Category = !string.IsNullOrWhiteSpace(newTicket?.Category) ? newTicket.Category : model?.Category ?? "Bug / Error",
            Priority = !string.IsNullOrWhiteSpace(newTicket?.Priority) ? newTicket.Priority : model?.Priority ?? "Medium",
            Description = !string.IsNullOrWhiteSpace(newTicket?.Description) ? newTicket.Description : model?.Description ?? ""
        };

        // Fallback from raw form collection if model binding misses prefix
        if (string.IsNullOrWhiteSpace(ticketData.Subject) && Request.HasFormContentType)
        {
            var form = Request.Form;
            var sub = form["NewTicket.Subject"].FirstOrDefault() ?? form["Subject"].FirstOrDefault();
            var cat = form["NewTicket.Category"].FirstOrDefault() ?? form["Category"].FirstOrDefault();
            var pri = form["NewTicket.Priority"].FirstOrDefault() ?? form["Priority"].FirstOrDefault();
            var desc = form["NewTicket.Description"].FirstOrDefault() ?? form["Description"].FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(sub)) ticketData.Subject = sub;
            if (!string.IsNullOrWhiteSpace(cat)) ticketData.Category = cat;
            if (!string.IsNullOrWhiteSpace(pri)) ticketData.Priority = pri;
            if (!string.IsNullOrWhiteSpace(desc)) ticketData.Description = desc;
        }

        var allowedCategories = new[] { "Bug / Error", "Transaction Issue", "Budget Issue", "Account & Security", "Feature Request", "Other" };
        var allowedPriorities = new[] { "Low", "Medium", "High", "Urgent" };

        ModelState.Clear();

        if (string.IsNullOrWhiteSpace(ticketData.Subject) || ticketData.Subject.Trim().Length < 3)
        {
            ModelState.AddModelError("NewTicket.Subject", "Subject is required and must be at least 3 characters.");
        }

        if (!allowedCategories.Contains(ticketData.Category))
        {
            ModelState.AddModelError("NewTicket.Category", "Please select a valid category.");
        }

        if (!allowedPriorities.Contains(ticketData.Priority))
        {
            ModelState.AddModelError("NewTicket.Priority", "Please select a valid priority level.");
        }

        if (string.IsNullOrWhiteSpace(ticketData.Description) || ticketData.Description.Trim().Length < 3)
        {
            ModelState.AddModelError("NewTicket.Description", "Description is required and must be at least 3 characters.");
        }

        if (!ModelState.IsValid)
        {
            var currentUserId = (User.GetUserId() ?? 0);
            var userTickets = await _db.SupportTickets
                .Include(x => x.ResolvedByAdmin)
                .Where(x => x.UserId == currentUserId)
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return View(nameof(Index), new HelpCenterIndexViewModel
            {
                IsAuthenticated = true,
                IsAdmin = User.IsInRole(UserRoles.Admin),
                Tickets = userTickets,
                NewTicket = ticketData
            });
        }

        var ticket = new SupportTicket
        {
            UserId = (User.GetUserId() ?? 0),
            Subject = ticketData.Subject.Trim(),
            Category = ticketData.Category,
            Priority = ticketData.Priority,
            Description = ticketData.Description.Trim(),
            Status = TicketStatuses.Open,
            IsSeenByAdmin = false,
            CreatedAt = DateTime.UtcNow
        };

        _db.SupportTickets.Add(ticket);
        await _db.SaveChangesAsync();

        // Add user alert
        _db.Alerts.Add(new Alert
        {
            UserId = ticket.UserId,
            Type = "Support",
            Title = "Ticket Submitted",
            Message = $"Ticket #{ticket.Id} ('{ticket.Subject}') has been received. Our admin team will review it soon."
        });

        // Notify admins about new ticket
        var admins = await _db.Users.Where(x => x.Role == UserRoles.Admin).ToListAsync();
        foreach (var admin in admins)
        {
            _db.Alerts.Add(new Alert
            {
                UserId = admin.Id,
                Type = "Support",
                Title = $"New Problem Report #{ticket.Id}",
                Message = $"A new {ticket.Priority} ticket was reported: '{ticket.Subject}' ({ticket.Category})."
            });
        }

        await _db.SaveChangesAsync();

        TempData["Success"] = $"Problem reported successfully! Ticket #{ticket.Id} has been submitted and our admin team has been notified.";
        return RedirectToAction(nameof(Index));
    }

    [Authorize]
    public async Task<IActionResult> Details(int id)
    {
        var ticket = await _db.SupportTickets
            .Include(x => x.User)
            .Include(x => x.ResolvedByAdmin)
            .SingleOrDefaultAsync(x => x.Id == id);

        if (ticket is null) return NotFound();

        var currentUserId = (User.GetUserId() ?? 0);
        var isAdmin = User.IsInRole(UserRoles.Admin);

        // Only ticket owner or admins can view ticket details
        if (!isAdmin && ticket.UserId != currentUserId)
        {
            return Forbid();
        }

        // If an Admin views an unseen ticket, mark it as seen so the highlighted "1" is removed
        if (isAdmin && !ticket.IsSeenByAdmin)
        {
            ticket.IsSeenByAdmin = true;
            await _db.SaveChangesAsync();
        }

        ViewData["Title"] = $"Ticket #{ticket.Id} - Help Center";
        ViewBag.IsAdmin = isAdmin;
        return View(ticket);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = UserRoles.Admin)]
    public async Task<IActionResult> UpdateResolution(UpdateTicketResolutionViewModel model)
    {
        var allowedStatuses = new[] { TicketStatuses.Open, TicketStatuses.InProgress, TicketStatuses.Resolved, TicketStatuses.Closed };
        if (!allowedStatuses.Contains(model.Status))
        {
            ModelState.AddModelError(nameof(model.Status), "Please select a valid resolution status.");
        }

        var ticket = await _db.SupportTickets
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Id == model.TicketId);

        if (ticket is null) return NotFound();

        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Failed to update ticket resolution. Please check the form.";
            return RedirectToAction(nameof(Details), new { id = model.TicketId });
        }

        var currentAdminId = (User.GetUserId() ?? 0);
        var previousStatus = ticket.Status;
        ticket.Status = model.Status;
        ticket.AdminNotes = string.IsNullOrWhiteSpace(model.AdminNotes) ? null : model.AdminNotes.Trim();
        ticket.UpdatedAt = DateTime.UtcNow;
        ticket.IsSeenByAdmin = true;

        if (model.Status is TicketStatuses.Resolved or TicketStatuses.Closed)
        {
            ticket.ResolvedAt = DateTime.UtcNow;
            ticket.ResolvedByAdminId = currentAdminId;
        }
        else
        {
            ticket.ResolvedAt = null;
            ticket.ResolvedByAdminId = null;
        }

        _db.AdminAuditLogs.Add(new AdminAuditLog
        {
            AdminUserId = currentAdminId,
            ActionType = "TicketUpdated",
            TargetUserId = ticket.UserId,
            Description = $"Admin changed ticket #{ticket.Id} ('{ticket.User.UserName}') from {previousStatus} to {ticket.Status}"
                          + (string.IsNullOrWhiteSpace(ticket.AdminNotes) ? "." : " with a resolution note.")
        });

        // Notify user about status update
        _db.Alerts.Add(new Alert
        {
            UserId = ticket.UserId,
            Type = "Support",
            Title = $"Ticket #{ticket.Id} Status: {ticket.Status}",
            Message = $"Your ticket '{ticket.Subject}' is now '{ticket.Status}'. {(string.IsNullOrWhiteSpace(ticket.AdminNotes) ? "" : "Resolution note: " + ticket.AdminNotes)}"
        });

        await _db.SaveChangesAsync();

        TempData["Success"] = $"Ticket #{ticket.Id} resolution status updated to '{ticket.Status}'.";
        return RedirectToAction(nameof(Details), new { id = ticket.Id });
    }

}
