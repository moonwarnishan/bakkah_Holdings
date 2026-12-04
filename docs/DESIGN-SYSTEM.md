# Design system

Source of truth: `src/BakkahHolding.Web/wwwroot/css/bakkah.css` (tokens and components), `bakkah-fonts.css` (Poppins 300 to 800, Noto Sans Bengali fallback) and `css/modules/*.css` (feature styles, tokens only). Load order in a layout: fonts, `bakkah.css`, module css, then the `ThemeStyle` view component (admin overrides).

**Rule:** colors come only from CSS variables. Never write a hex color in a view. `GapCloserTests.Views_never_hardcode_hex_colors` enforces this; the only exception is the `<input type="color">` fallback in the theme editor.

## Tokens

| Token | Light | Purpose |
|---|---|---|
| `--primary` | `#E11D2E` | Brand red, buttons, accents |
| `--primary-dark` | `#B3121F` | Hover |
| `--ink`, `--ink-soft` | `#15151A`, `#5B5B66` | Text |
| `--bg`, `--surface`, `--surface-alt` | white, white, `#F5F4F1` | Backgrounds |
| `--border` | black 5% | Hairlines (white 10-15% in dark) |
| `--footer-bg` | `#141416` | Dark footer |
| `--success`, `--warning`, `--danger`, `--info` | status colors | Alerts and badges |

Fixed (not admin themable): radii (`--radius-sm`, `--radius`, `--radius-lg`, `--radius-pill`), shadows, `--font-sans`, container and header sizes.

Dark mode swaps the same tokens under `[data-theme="dark"]` (surfaces `#0B0B0C` and `#141416`). With no explicit choice the `prefers-color-scheme` media query applies.

## Dark-mode persistence

`[data-theme-toggle]` (in `wwwroot/js/bakkah.js`) writes the choice to `localStorage` and to the `bk-theme` cookie (one year, `SameSite=Lax`). The server reads the cookie in `BakkahPage.ThemeAttribute` and renders `<html data-theme="...">`, so the first paint already has the right theme. When the cookie is absent the admin default (`Localization.DefaultTheme`) is used.

## Admin theme overrides

Admin > Site settings > Theme stores light and dark values per token. `ThemeStyleViewComponent` emits them as `:root{...}` and `[data-theme="dark"]{...}` in a CSP-nonce `<style id="bk-theme-vars">`. Every value is checked by `ThemeTokens.IsSafeColor` and `IsSafeFontFamily` before output, so a stored value cannot inject CSS.

## Components

* **Layout:** `.container`, `.container-narrow`, `.section`, `.section-alt`, `.section-dark`, `.grid`, `.stack`, `.cluster`, `.flex`.
* **Typography:** headings extrabold and tight; `.eyebrow` (red, xs, semibold, wide tracking, uppercase); `.lead`.
* **Buttons:** pill, semibold, wide tracking. `.btn-primary` (hover primary-dark), `.btn-outline`, `.btn-outline-light` (on dark), `.btn-dark`, `.btn-ghost`, `.btn-danger`, sizes `.btn-sm` and `.btn-lg`.
* **Cards:** `.card` white, `rounded-2xl`, 5% border, soft shadow; `.card-lift` hover border red 30%.
* **Forms:** `.form-group`, `.label`, `.input`, `.textarea`, `.select`, `.check`, `.switch`, `.form-hint`, `.form-error`.
* **Data:** `.table-wrap`, `.table`, `.badge-*`, `.pagination`, `.tabs`, `.modal`, `.alert-*`, `.toast`, `.progress`, `.kv`, `.empty-state`.
* **Site chrome:** `.site-header` (fixed, blurred, shrinks on scroll, red underline on nav hover), `.mobile-drawer`, `.site-footer`, `.lang-switch`, `.theme-toggle`, `.breadcrumb`, `.hero`, `.page-hero`.
* **Team:** `.team-grid`, `.team-card`, `.team-photo`, `.team-body`, `.team-name`, `.team-role`, `.bio`, `.bio-toggle` (photo grayscale to color on hover, 4-column grid).
* **Dashboards (admin, user, agent):** `.dash-shell`, `.dash-sidebar`, `.dash-main`, `.dash-topbar`, `.dash-content`, `.page-header`, `.stat-grid`, `.stat-card`.

Layout uses logical properties (inline and block) so the CSS is RTL-safe. Legacy admin screens still use Bootstrap utility classes inside `_DashboardLayout`; new work should use the classes above.

## Localization in views

All visible text goes through `L("key")` with an entry in both `Resources/i18n/en/*.json` and `Resources/i18n/bn/*.json`. `GapCloserTests` fails on hard-coded English text nodes, on hard-coded `placeholder`, `title`, `alt`, `aria-label` and `data-confirm` attributes, on missing keys and on Bangla values that are copies of the English text.
