# Web
MVC controllers, Razor views, Areas, static assets, i18n, startup.

## Key files
- Program.cs - pipeline; Startup/FoundationServiceExtensions.cs - core service wiring.
- Startup/DatabaseInitializerHostedService.cs - migrate + seed after startup (pages may 500 briefly).
- Modules/*WebModule.cs - per-feature web DI (hosted services, HttpClients).
- Security/Permissions.Authorization.cs - `[HasPermission]`, policy provider, SuperAdmin bypass; LandingPages.cs.
- Areas/Admin|Agent|User/Controllers + Views; Areas/Identity/Pages - auth pages.
- Controllers/ - public site, PaymentCallbackController (SSLCommerz), LeadCaptureController.
- Localization/JsonLocalizer.cs; Resources/i18n/{en,bn}/*.json - all UI text.
- Views/Shared/_Layout.cshtml, _DashboardLayout.cshtml, _DashboardSidebar.cshtml (permission-filtered).
- wwwroot/css/bakkah.css (theme + dark), wwwroot/js/bakkah.js, js/modules/*.js (per feature).
- Middleware/ - CSP, global exception handler, site context.

## Rules
- Every action has `[HasPermission]`; anonymous endpoints must be explicit and rate limited.
- No inline style/script (CSP + test). Put JS in wwwroot/js/modules.
- Add i18n keys to both en and bn files.
- Sidebar entries are gated by permission; add new pages there too.
- Dev quick-login files are temporary; remove before production.

## Risky areas
- appsettings.json must keep secrets empty; real values go in Development.json/env.
- PaymentCallbackController is public; validate server-side only.
- wwwroot/lib is vendored; do not edit.

## Docs (paths relative to repo root)
- ../docs/DESIGN-SYSTEM.md
- ../docs/I18N-GLOSSARY.md
- ../docs/ROLES-AND-PERMISSIONS.md
