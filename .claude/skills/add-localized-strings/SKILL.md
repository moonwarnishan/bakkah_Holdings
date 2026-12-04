---
name: add-localized-strings
description: Use when adding or changing any user-visible text (English and Bangla).
---
1. Pick the feature's JSON file under `src/BakkahHolding.Web/Resources/i18n/en/` (or create one named after the feature).
2. Add the same keys to the matching file in `.../i18n/bn/` (Bangla text; do not leave English copies).
3. Use the localizer in views/controllers (see how an existing view of the same area does it); never hard-code text.
4. Flag new Bangla strings as needing native proofreading in `../docs/I18N-GLOSSARY.md` terms if a term is new.
