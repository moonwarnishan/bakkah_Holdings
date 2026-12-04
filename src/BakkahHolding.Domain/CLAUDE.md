# Domain
Entities, enums, constants. Depends on nothing (no EF, no ASP.NET).

## Key files
- Constants/Permissions.cs - permission catalog + `DefaultRoleGrants` (role -> permissions).
- Constants/RoleNames.cs - built-in role names (SuperAdmin etc.).
- Constants/LeadConstants.cs, AppConstants.cs - shared constants.
- Common/BaseEntity.cs, Bilingual.cs - base class and en/bn name helper.
- Common/ListingRules.cs - property listing business rules.
- Entities/Commerce/ - Booking, Lease, Payment.
- Entities/Leads/ - Lead, LeadActivity, lookups, AI entities, LeadRules.
- Entities/ServiceCatalog.cs, TeamEntities.cs, Setting.cs, MenuItem.cs - DB-driven catalog, team, settings, menus.

## Rules
- Bilingual fields use `NameEn`/`NameBn` style (see Bilingual.cs).
- Adding an entity: add EF config in Infrastructure/Data/Configurations, then a migration (skill `add-ef-migration`).
- Adding a permission: constant + catalog entry + `DefaultRoleGrants` + en/bn label keys.

## Risky areas
- Permission string values are stored in role claims in the DB; renaming one orphans grants.
- Enum numeric values are persisted; never reorder, only append.
- Payment entity is part of an append-only ledger; do not add update paths.

## Docs (paths relative to repo root)
- ../docs/DATA-MODEL.md
- ../docs/ROLES-AND-PERMISSIONS.md
