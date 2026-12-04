# Operations

## Configuration and secrets

* `appsettings.json` holds no secrets. Local secrets live in `appsettings.Development.json` (never committed) or in environment variables (`ConnectionStrings__DefaultConnection`, `Seed__AdminPassword`).
* The first start creates the super admin `admin@bakkahholdings.com` only when `Seed:AdminPassword` (env `SEED_ADMIN_PASSWORD` in Docker) is set.
* `Seed:Demo=true` (plus `Seed:DemoPassword`) loads demo content. Never enable it in production.
* SSLCommerz credentials are entered in Admin > Payment settings, not in configuration files.

## Build and test

```
dotnet build BakkahHolding.slnx
dotnet test BakkahHolding.slnx
```

The suite covers foundation, permissions, localization parity and completeness, the branding scan, the hex-color scan, payments (replay, mismatch, review, reconciliation), booking, rent, services, team, public pages in both cultures and themes, and dashboards.

## Logs and data

Runtime logs are written to `src/BakkahHolding.Web/logs/`. The folder is ignored by git and by the Docker context; never commit log files. Data Protection keys live in `DataProtection-Keys/`; back them up, because the stored SSLCommerz password cannot be decrypted without them.

## Deployment

See `DEPLOYMENT.md` (Docker and Jenkins) and `.env.example`. Health checks are configured in `src/BakkahHolding.Web/HealthChecks/`.
