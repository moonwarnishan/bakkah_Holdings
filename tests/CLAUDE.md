# Tests
- BakkahHolding.Tests - xunit unit + SQL integration. Infrastructure/BakkahWebFactory.cs hosts the app; Sql/SqlTestSupport.cs makes throwaway DBs.
- BakkahHolding.UiTests - Playwright (Chromium). UiFixture.cs/UiEnvironment.cs set up host + DB; README.md has setup.
- Files are named by module (PaymentsTests, LT1Lead*, RentModuleTests, ...).

## Rules
- DB comes from `BAKKAH_TEST_SQL` or `ConnectionStrings:TestSql`. NEVER `DefaultConnection`.
- Each test run uses a throwaway DB that is dropped afterwards.
- Run a single class with `--filter "FullyQualifiedName~Name"`.
- UI tests skip (not fail) if Chromium or SQL is missing.
- New feature = new test file named for the module.

## Risky areas
- A test forbids inline styles/scripts in views.
- `UiTests/artifacts` is generated output; ignore it.

## Docs (paths relative to repo root)
- ../docs/TESTING.md
