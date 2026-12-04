# Bakkah Holding Ltd

ASP.NET Core (net10) MVC + Razor, Clean Architecture, EF Core + SQL Server, ASP.NET Identity, bilingual (en/bn), dark mode.
Real estate, services marketplace, SSLCommerz payments, leads CRM with AI. Solution: `BakkahHolding.slnx`.

## Where things live
- `src/BakkahHolding.Domain` - entities, enums, `Constants/Permissions.cs` (permission catalog). No dependencies.
- `src/BakkahHolding.Application` - services, DTOs, interfaces, settings keys, DI per feature (`DependencyInjection.Modules/`).
- `src/BakkahHolding.Infrastructure` - EF DbContext, migrations, seeders, repos, payments, leads, jobs.
- `src/BakkahHolding.Web` - controllers, Areas (Admin, Agent, User, Identity), views, wwwroot, i18n JSON, `Modules/` (web DI).
- `tests/BakkahHolding.Tests` - unit + SQL integration tests (xunit).
- `tests/BakkahHolding.UiTests` - Playwright browser tests.
- `docs/` - in-repo docs. `../docs/` (outside repo) - full module docs.

## Detailed docs (relative to this folder)
- docs/ARCHITECTURE.md
- docs/DESIGN-SYSTEM.md
- docs/PAYMENTS.md
- docs/OPERATIONS.md
- ../docs/MODULES.md
- ../docs/DATA-MODEL.md
- ../docs/ROLES-AND-PERMISSIONS.md
- ../docs/CONFIGURATION.md
- ../docs/LEADS-ARCHITECTURE.md
- ../docs/TESTING.md
- ../docs/RUNBOOK.md
- ../docs/GAPS-AND-DECISIONS.md

## Commands
- Build: `dotnet build BakkahHolding.slnx`
- Run: `dotnet run --project src/BakkahHolding.Web` (DB: `docker compose up -d`, needs `.env`)
- One test class: `dotnet test tests/BakkahHolding.Tests --filter "FullyQualifiedName~PaymentsTests"`
- UI tests (needs Chromium): `dotnet test tests/BakkahHolding.UiTests --filter "FullyQualifiedName~AdminUiTests"`
- Add migration: see skill `add-ef-migration`.
- Tests use `ConnectionStrings:TestSql` (local Docker) or env `BAKKAH_TEST_SQL`. NEVER point tests at `DefaultConnection`.

## Rules for every change
- Secrets live only in `.env` and gitignored `appsettings.Development.json`. Never commit or print them.
- No inline `style=` or inline `<script>` in views (a test enforces it). Use `wwwroot/css/bakkah.css` and `wwwroot/js`.
- All user-visible text goes through the JSON localizer: add keys to BOTH `Resources/i18n/en` and `bn`.
- Protect every controller/action with `[HasPermission(Permissions.X.Y)]`; add new permissions to the catalog + `DefaultRoleGrants`.
- POST actions need anti-forgery. Check ownership on user data (no IDOR).
- Money: BDT, decimal, via `MoneyFormatter`; payments are confirmed only through the idempotent `ConfirmPayment`.
- Site content (name, logo, menus, theme, contact) comes from `ISiteSettings`/DB, never hard-coded.
- Background jobs must take `IDistributedJobLock`.
- Never edit applied migrations or the model snapshot by hand.
- Bakkah theme tokens and dark-mode tokens live in `bakkah.css`; do not add other CSS frameworks.
- The dev quick-login (`_DevQuickLogin.cshtml`, `dev-quick-login.*`) is temporary; do not extend it.

## How to work
- Grep before reading files. Never read `bin/`, `obj/`, `logs/`, `wwwroot/lib`, `Migrations/*.Designer.cs`.
- Show a plan for changes touching more than 3 files.
- Run only the relevant test class, not the whole suite, unless asked.

## Keeping context files current
When a change adds, moves, or renames a folder or key file, or introduces a new rule, update the relevant CLAUDE.md in the same change. If you search in the wrong place or break a convention, add one short line to the right CLAUDE.md. Never let a CLAUDE.md exceed its size limit; move long content to docs/ and leave a path reference.
