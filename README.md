# Bakkah Holding Ltd portal

Real-estate portal for Bakkah Holding Ltd (bakkahholdings.com). ASP.NET Core MVC on .NET 10, Clean Architecture, SQL Server.

## What it does

* Property and project listings, agents, blog, careers, FAQ, contact and newsletter.
* **Services marketplace** (AC servicing, plumbing, electrical, cleaning, painting and more): a database-driven catalog. Customers request and pay; admins assign users who hold the Service Provider role.
* **Payments** with SSLCommerz Easy Checkout, server-side validation, idempotent IPN and redirect confirmation, reconciliation, a manual bank-transfer fallback and an append-only ledger.
* **Booking and installments** (deposit percentage, self-managed schedule, optional gateway EMI for a down payment) and **rent collection** (leases, monthly invoices, reminders, grace days, configurable late fee).
* **Role and permission system** (SuperAdmin, Agent, User, ServiceProvider, Accountant, plus admin-defined roles).
* **Fully admin-configurable site**: branding, contact, social, SEO, menus, footer, currency, languages, theme tokens (light and dark), payment, deposit, late fee and EMI settings.
* **Team and board** pages (`/team`, `/team/{slug}`) with admin-defined groups.
* **English and Bangla** everywhere, **dark mode** (cookie plus localStorage) and the Bakkah visual design (red `#E11D2E`, Poppins, pill buttons).

## Quick start

```
dotnet build BakkahHolding.slnx
dotnet test BakkahHolding.slnx
dotnet run --project src/BakkahHolding.Web
```

Set a SQL Server connection string (`ConnectionStrings__DefaultConnection`) and, on first start, `Seed__AdminPassword` to create the super admin `admin@bakkahholdings.com`. Add `Seed__Demo=true` and `Seed__DemoPassword` for sample data in development. Never put secrets in `appsettings.json`.

Docker: copy `.env.example` to `.env`, fill it in and run `docker compose up -d --build` (see `DEPLOYMENT.md`).

## First-time admin checklist

1. Sign in as the super admin and change the password.
2. Admin > Site settings: branding, contact, social, SEO, currency, languages and theme.
3. Admin > Payment settings: SSLCommerz store id, password and mode; register the callback URLs shown there; set the bank-transfer details.
4. Admin > Services: review the starter catalog and set prices.
5. Admin > Roles: review the permission matrix; assign the Service Provider and Accountant roles.
6. Admin > Menus, Team and Pages: adjust content in English and Bangla.

## Documentation

* [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md): layers, modules, security, seeding, background services.
* [`docs/DESIGN-SYSTEM.md`](docs/DESIGN-SYSTEM.md): tokens, components, dark mode, localization rules.
* [`docs/PAYMENTS.md`](docs/PAYMENTS.md): gateway, confirmation rules, bookings, installments, rent.
* [`docs/OPERATIONS.md`](docs/OPERATIONS.md): configuration, tests, logs, deployment.
* [`DEPLOYMENT.md`](DEPLOYMENT.md): Docker and Jenkins.
