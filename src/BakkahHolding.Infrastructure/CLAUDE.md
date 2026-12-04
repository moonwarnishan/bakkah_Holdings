# Infrastructure
EF Core, seeding, payments, leads, jobs, external integrations.

## Key files
- Data/ApplicationDbContext.cs - DbContext; Data/Configurations/ has entity mappings.
- Data/DataSeeder*.cs - Production (roles, super admin, lookups, settings, menus), Demo (gated by `Seed:Demo`).
- Migrations/ - EF migrations (generated).
- Services/Payments/PaymentService.cs - SSLCommerz init/validate; idempotent `ConfirmPayment` (success + IPN).
- Services/Payments/PaymentLedgerService.cs - append-only ledger. BankTransferService.cs - fallback.
- Services/Booking/, Rent/ - bookings, installments, rent invoices, late fees.
- Services/Leads/ - capture, dedupe, pipeline, tasks/SLA, comm, insights, AI (AiSettingsService).
- Services/Roles/, PermissionService.cs - role and permission management and sync.
- Services/Menus/, Team/, Services/ - menus, team module, service catalog.
- Jobs/JobLocks.cs - `IDistributedJobLock` (sp_getapplock).
- Auditing/ - audit log. DependencyInjection.Modules/ - per-feature DI.

## Rules
- Background jobs must acquire a job lock and expose a health check.
- Secrets (SSLCommerz, AI keys, SMTP) are encrypted with `ISecretProtector`; mask on display.
- Seeders must be idempotent. Only the super admin is seeded in production.
- Migrations: use skill `add-ef-migration`.

## Risky areas
- ConfirmPayment is shared by success and IPN callbacks; keep it idempotent.
- Do not edit generated Migrations or the snapshot by hand.
- Never run against the remote DB from tests.

## Docs (paths relative to repo root)
- ../docs/PAYMENTS.md (also docs/PAYMENTS.md)
- ../docs/DATA-MODEL.md
- ../docs/RUNBOOK.md
