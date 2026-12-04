---
name: add-admin-feature
description: Use when adding a new permission-protected admin page or CRUD (controller, view, sidebar entry, permission, i18n).
---
1. Permission: add a constant in `src/BakkahHolding.Domain/Constants/Permissions.cs`, include it in the catalog and `DefaultRoleGrants`.
2. Controller: `src/BakkahHolding.Web/Areas/Admin/Controllers/<Name>Controller.cs`, class-level `[HasPermission(Permissions.X.Y)]` (copy `ServiceCategoriesController.cs`).
3. Service: interface in Application (`Interfaces/` or feature folder), implementation in Infrastructure/Services/<Feature>; register in that feature's `DependencyInjection.Modules/*Module.cs` (both layers).
4. Views: `Areas/Admin/Views/<Name>/`; no inline style/script; JS in `wwwroot/js/modules/<name>.js`.
5. Sidebar: add the entry in `Views/Shared/_DashboardSidebar.cshtml`, gated by the permission.
6. i18n: keys in `Resources/i18n/en/<file>.json` and `bn/<file>.json`.
7. Tests: add a test file in `tests/BakkahHolding.Tests` covering 403 without permission and the happy path; run it with `--filter`.
