# BakkahHolding.UiTests

Real browser tests (xunit + Microsoft.Playwright, Chromium). The app is hosted with `WebApplicationFactory`
on a real Kestrel port (`UseKestrel(0)`) against a throwaway SQL Server database that is created on start
and dropped on exit. The production seed plus the demo seed run, so team, services and menus exist.

## One-time setup

```
dotnet build tests/BakkahHolding.UiTests
pwsh tests/BakkahHolding.UiTests/bin/Debug/net10.0/playwright.ps1 install chromium
```

If Chromium is not installed, SQL Server is unreachable, or no connection string is found, every test is
reported as **skipped** with the reason (nothing fails).

## Run

```
dotnet test tests/BakkahHolding.UiTests
```

Database: env `BAKKAH_TEST_SQL` (a connection string; its database name is replaced by a throwaway name), otherwise
`ConnectionStrings:TestSql` from `src/BakkahHolding.Web/appsettings.Development.json`. Neither is ever printed.

Screenshots go to `tests/BakkahHolding.UiTests/artifacts` (gitignored).

## Coverage

- Home, team, services, contact in light/dark and en/bn: `html lang`, `data-theme` persisted after reload, no console
  errors or failed script/style loads, no horizontal overflow at 375px and 1280px, body text contrast >= 4.5.
- Language switch changes visible text; team card bio expands/collapses.
- Super admin login and full sidebar; limited-role user sees only permitted sidebar items and gets the branded 403 page
  (real 403 status) by direct URL.
- Admin theme colour edit and header menu edit show up on the public site.
