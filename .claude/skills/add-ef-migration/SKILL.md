---
name: add-ef-migration
description: Use when an entity or EF configuration changes and a database migration is needed.
---
1. Edit entity in Domain and mapping in `Infrastructure/Data/Configurations/`.
2. From repo root: `dotnet ef migrations add <Name> --project src/BakkahHolding.Infrastructure --startup-project src/BakkahHolding.Web`
3. Review the generated file for data loss; never hand-edit the snapshot.
4. Verify on a throwaway DB only (`ConnectionStrings:TestSql`); run `--filter "FullyQualifiedName~SqlMigrationTests"`.
5. The app applies migrations on startup (DatabaseInitializerHostedService); do not run `database update` against the remote DB without asking.
