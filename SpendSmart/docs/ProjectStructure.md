# Project structure

`Program.cs` registers MVC and the scoped greeting service, then configures the request pipeline. Static files are served before the custom logging middleware. Routing follows logging, and the monthly report route is registered before the conventional default route.

| Folder | Purpose |
|---|---|
| `Controllers` | MVC endpoints. Phase 1 contains Home, Dashboard, Transactions, Wallets, and Reports. |
| `Views` | Razor UI grouped by controller. `_Layout.cshtml` provides the shared sidebar and top bar. |
| `Services` | Small services registered through dependency injection. |
| `Middleware` | Cross-cutting request processing. `RequestLoggingMiddleware` logs method, path, status, and duration. |
| `wwwroot` | Browser assets, including the SpendSmart theme stylesheet. |
| `docs` | Build notes and phase documentation. |

## Request flow

Browser request -> middleware pipeline -> route selection -> controller action -> Razor view -> HTML response.

The `ViewBag` tagline on the landing page demonstrates a dynamic value for one request. The dashboard uses `ViewData["Title"]` for metadata and `ViewBag.Greeting` for the injected time-of-day greeting. These are deliberately visible examples for the MVC syllabus.
