# Application
Services, DTOs, interfaces. References Domain only.

## Key files
- DependencyInjection.cs - registers core services; calls `DependencyInjection.Modules/ModulesRegistration.cs`.
- DependencyInjection.Modules/*Module.cs - one DI file per feature (Booking, Payments, Rent, Leads*, Services, Team, SettingsCms...).
- Interfaces/ - contracts implemented in Infrastructure.
- Settings/SettingKeys.cs, SettingsDefaults.cs, ThemeTokens.cs, SiteSettingsModel.cs - configurable site settings.
- Services/SiteSettings.cs - cached bilingual `ISiteSettings`.
- Services/Leads/LeadNormalizer.cs - phone/email normalization (Bangladesh aware) for dedupe.
- Services/Leads/LeadScopeFilter.cs - role-based lead visibility.
- Services/BookingInstallments/, Rent/ - installment and rent logic.
- Services/MoneyFormatter.cs - BDT formatting.
- Navigation/ - menu models.

## Rules
- New feature services register in that feature's `*Module.cs`, not in DependencyInjection.cs.
- No EF Core or HttpContext here; use interfaces.
- Every new setting needs a key in SettingKeys and a default in SettingsDefaults.

## Risky areas
- LeadNormalizer output is used as the dedupe key; changing it affects existing leads.
- LeadScopeFilter is the visibility gate; always apply it to lead queries.

## Docs (paths relative to repo root)
- ../docs/ARCHITECTURE.md (also docs/ARCHITECTURE.md)
- ../docs/CONFIGURATION.md
