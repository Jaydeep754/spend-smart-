using Microsoft.AspNetCore.Mvc;

namespace SpendSmart.Controllers;

public class WalletsController : Controller
{
    public IActionResult Index() => View();
}
