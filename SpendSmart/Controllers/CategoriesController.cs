using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Controllers;

[Microsoft.AspNetCore.Authorization.Authorize(Roles = UserRoles.Admin)]
public class CategoriesController : Controller
{
    private readonly SpendSmartDbContext _db;
    public CategoriesController(SpendSmartDbContext db) => _db = db;

    public async Task<IActionResult> Index() => View(await _db.Categories.OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? name, string? type, string? color)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var trimmed = name.Trim();
            var normalizedType = type == "Income" ? "Income" : "Expense";
            var existing = await _db.Categories
                .FirstOrDefaultAsync(x => x.Name.ToLower() == trimmed.ToLower() && x.Type == normalizedType);
            if (existing is not null)
            {
                // Re-activate instead of creating a duplicate (duplicate names break lookups by name).
                if (existing.IsActive)
                    TempData["Error"] = $"A {normalizedType} category named '{existing.Name}' already exists.";
                else
                    existing.IsActive = true;
            }
            else
            {
                _db.Categories.Add(new Category { Name = trimmed, Type = normalizedType, Color = IsHexColor(color) ? color!.Trim() : "#0F766E" });
            }
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Colors are rendered inside style="" attributes, so anything but #RRGGBB could inject CSS.</summary>
    private static bool IsHexColor(string? value) =>
        value is not null && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(), "^#[0-9A-Fa-f]{6}$");

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var category = await _db.Categories.FindAsync(id);
        if (category is not null) { category.IsActive = false; await _db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Index));
    }
}
