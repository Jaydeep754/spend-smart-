using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpendSmart.Data;
using SpendSmart.Models;

namespace SpendSmart.Controllers;

[Microsoft.AspNetCore.Authorization.Authorize(Roles = "Admin")]
public class CategoriesController : Controller
{
    private readonly SpendSmartDbContext _db;
    public CategoriesController(SpendSmartDbContext db) => _db = db;

    public async Task<IActionResult> Index() => View(await _db.Categories.OrderBy(x => x.Type).ThenBy(x => x.Name).ToListAsync());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string type, string color)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            _db.Categories.Add(new Category { Name = name.Trim(), Type = type == "Income" ? "Income" : "Expense", Color = string.IsNullOrWhiteSpace(color) ? "#0F766E" : color });
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var category = await _db.Categories.FindAsync(id);
        if (category is not null) { category.IsActive = false; await _db.SaveChangesAsync(); }
        return RedirectToAction(nameof(Index));
    }
}
