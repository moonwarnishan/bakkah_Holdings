# Architecture

Bakkah Holding Ltd real-estate portal (ASP.NET Core MVC, net10). Bakkah owns the properties it lists, so there are no owner payouts.

## Solution layout (Clean Architecture)

| Project | Responsibility |
|---|---|
| `src/BakkahHolding.Domain` | Entities, enums, constants (`RoleNames`, `Permissions`, `AppConstants`), `Bilingual` and `MoneyFormatter` helpers. No dependencies. |
| `src/BakkahHolding.Application` | Interfaces (`ISiteSettings`, `IPaymentService`, `ILocalizer`, ...), settings model (`SiteSettingsModel`), calculators and validators. Depends on Domain only. |
| `src/BakkahHolding.Infrastructure` | EF Core `ApplicationDbContext`, migrations, seeders, service implementations, one `DependencyInjection.Modules/*Module.cs` per feature. |
| `src/BakkahHolding.Web` | MVC controllers, Razor views, areas (`Admin`, `User`, `Agent`, `Identity`), view components, background services, middleware, static assets. |
| `tests/BakkahHolding.Tests` | xUnit unit, integration (`BakkahWebFactory`, in-memory host) and static release-gate tests. |

## Feature modules

Each feature registers itself in `Infrastructure/DependencyInjection.Modules/*Module.cs` (services) and `Web/Modules/*WebModule.cs` (hosted services, filters). Modules: roles and permissions, settings CMS, public site, services marketplace, payments, booking and installments, rent, team, dashboards.

## Cross-cutting rules

* **Authorization.** Every action carries `[HasPermission(Permissions.X.Y)]`, `[Authorize]`, or an explicit `[AllowAnonymous]` (public pages and gateway callbacks). `SuperAdmin` bypasses permission checks and cannot be edited or deleted. Roles are data; permissions are `permission` claims on `AspNetRoleClaims`. Reflection tests in `GapCloserTests` and `T1AccessAndGuardTests` fail the build when an action is undeclared.
* **Ownership.** Customer and provider endpoints always filter by the signed-in user id (no IDOR).
* **Localization.** `Resources/i18n/{en,bn}/*.json` (flat key/value, one file per module, loaded by `LocalizationStore`). Views call `L("key")`; admin-editable content has English and Bangla columns and is read with `Bilingual.Pick`. English and Bangla key sets must stay identical (`GapCloserTests`). Legacy admin, user and agent screens use the `legacy.*` keys in `legacy.json`.
* **Settings.** `ISiteSettings` (cached; `EnsureDefaultsAsync` seeds defaults) is the single source for branding, contact, social, SEO, theme tokens, currency, language, footer, payment, deposit, late fee, EMI tenures and grace days. No business data is hard-coded in views.
* **Money.** `decimal`, BDT by default, formatted by `IMoneyFormatter` (symbol, position and grouping come from settings). `PriceFormatter` produces compact Lakh/Crore or Million text; its unit words are bilingual and the system follows the configured digit grouping. Amounts are validated on the server.
* **Security.** CSP with per-request nonce (`ContentSecurityPolicyMiddleware`, `CspNonceTagHelper`), antiforgery on forms (gateway browser callbacks are the only CSRF-exempt POSTs), Data Protection for the SSLCommerz store password (never returned to the client), secrets only in `appsettings.Development.json` or the environment, never in `appsettings.json`.
* **Audit.** `AuditLog` records admin actions. `PaymentLedgerEntry` is append-only and records every money event.

## Property status automation

`PropertyStatusGuard` drives `Available / Reserved / Sold / Rented` from bookings and leases.

## Background services

| Service | Interval | Job |
|---|---|---|
| `PaymentReconciliationService` | 3 min (45 s start delay) | Queries the gateway for pending payments and settles them through the same idempotent confirm path as the redirect and IPN. |
| `BookingMaintenanceService` | 5 min; reminders hourly | Expires unpaid reservations, marks overdue installments, sends installment reminders. |
| `RentBackgroundService` | hourly | Generates monthly `RentInvoice`s, sends reminders, applies grace days and the configured late fee. |
| `ContactInboxPollingService` | configured | Optional IMAP polling for contact replies. |
| `ThumbnailBackfillService` | startup | Backfills image thumbnails. |

## Seeding

`DataSeeder` (Infrastructure/Data) runs on startup.

* **Production seed** (always, idempotent, additive): roles and permission matrix, super admin (only when `Seed:AdminPassword` is configured), lookups, legal pages with Bangla text, default site settings, default header and footer menus, and a price-free **starter service catalog** (AC servicing, plumbing, electrical, cleaning, painting; every item is "price on request" until an admin sets a price). Existing rows and admin edits are never overwritten, and the starter catalog is created only when the catalog table has never held a row.
* **Demo seed** (only when `Seed:Demo` is `true`): sample properties, team and board, priced services. Never enable in production.

## Request flow for a payment

1. A customer pays a booking due, installment, rent invoice or service request. `IPaymentService.CreateSessionAsync` validates the amount (10.00 to 500000.00 BDT per session) and creates a `Payment` with a fresh `tran_id`.
2. The browser is redirected to SSLCommerz. Over-cap amounts or a disabled gateway fall back to a manual bank-transfer record confirmed by an admin.
3. Success, fail and cancel (browser POST) and IPN (server POST) call the same `ConfirmPaymentAsync(tran_id)`. It calls the validation API and requires matching `tran_id`, amount, currency and status `VALID` or `VALIDATED`. `risk_level=1` goes to `Review`. Mismatches never settle.
4. A paid payment writes balanced ledger entries once; repeats are no-ops.
