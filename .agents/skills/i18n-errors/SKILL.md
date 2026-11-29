---
name: i18n-errors
description: Use when adding or changing any user-facing text, translation keys, error codes returned by the API, error messages shown in the UI, number/date/currency display, or Arabic/English RTL-LTR layout — in the dashboard, backend or Flutter app. Defines where translations live, the ERR_ error code contract between backend and UI, how to add a new code end to end, and bidi rules for mixed Arabic/Latin content.
---

# Translations, error codes and RTL

## Ground truth

**Dashboard translations** — `web-dashboard/src/lib/i18n.ts` merges:
- `src/locales/ar.json`, `src/locales/en.json` (root keys, e.g. `ui.*`)
- `src/locales/{ar,en}/common.json` → `common.*`
- `src/locales/{ar,en}/inventory.json` → `inventory.*`
- `src/locales/{ar,en}/errors.json` → `errors.*`

Lookup: `getTranslation(locale, 'a.b.c', fallback?)`; returns the fallback or the key itself when missing. Language comes from `useSettings()` (`effectiveLanguage`, `isAr`). The codebase has ~2,700 `isAr ? '…' : '…'` ternaries — legacy, do not add more.

**Error translations** — `errors.json` is grouped `ERR.<DOMAIN>.<CODE>`: `INVENTORY`, `PURCHASES`, `EXPENSES`, `TREASURY`, `AUTH`, `POS`, `LOYALTY`, `PARTNERS`, `RECURRING`, `SALES`, `CUSTOMER`, `CONCURRENCY`, `BACKUP`, `AUDIT`, `LEDGER`, `DATABASE`. Code naming inside groups is inconsistent (some `ERR_X`, some `X`). Example in use: `LoginView.tsx` maps `ERR_INVALID_CREDENTIALS` → `errors.ERR.AUTH.ERR_INVALID_CREDENTIALS`.

**Backend errors** — mostly `{ success: false, errorCode: "ERR_…", message: "<Arabic text>" }` or `ApiResponse<T>.Fail(errorCode, domain)`. 39 places return `ex.Message`.

**Flutter** — `mobile-app/lib/l10n/` with `generate: true` (gen-l10n ARB files). Many strings are still hardcoded Arabic in widgets.

## The error code contract (new and changed code)

1. The backend returns a stable machine code, never prose as the contract:
   ```json
   { "success": false, "errorCode": "ERR_INSUFFICIENT_STOCK", "domain": "INVENTORY",
     "metadata": { "productId": "…", "requested": 5, "available": 2 }, "timestamp": "…" }
   ```
   Use `ApiResponse<T>.Fail("ERR_…", "DOMAIN", metadata)`. A `message` field may exist for logs/debugging but the UI must not depend on it.
2. Codes: `ERR_` + `UPPER_SNAKE_CASE`, specific to the cause (`ERR_SHIFT_ALREADY_CLOSED`, not `ERR_OPERATION_FAILED`). Reuse an existing code if it means exactly the same thing.
3. `domain` is one of the groups above (or a new group added to both `errors.json` files).
4. The UI translates with `errors.ERR.<domain>.<errorCode>` and falls back to a generic message — never shows the raw code or a stack trace to the user.
5. `metadata` carries values for the message (`{available}`), not translated text.

### Adding a new error code — all four steps in one change
1. Backend returns it with the right HTTP status.
2. `web-dashboard/src/locales/ar/errors.json` → `ERR.<DOMAIN>.<CODE>`: Arabic text.
3. `web-dashboard/src/locales/en/errors.json` → same key: English text.
4. If the Flutter app calls that endpoint, add it to its ARB files too.

## Text rules

1. No hardcoded user-facing strings in new code: labels, buttons, headers, placeholders, toasts, confirmations, empty states, `title`/`aria-label`.
2. Every key exists in **both** `ar` and `en` with real translations. Never copy English into the Arabic file or leave a key out.
3. Key names describe meaning, grouped by feature: `warehouses.shelves.addButton`, not `button1` or the English sentence.
4. One language per screen: no Arabic badge on an English screen or vice versa. Data entered by users (product names) is shown as entered.
5. Interpolation, not concatenation: `"Only {available} left"`, not `"Only " + n + " left"` (word order differs in Arabic).
6. Do not translate codes, SKUs, barcodes, invoice numbers or currency codes.
7. Iraqi Arabic users: use clear Modern Standard Arabic for UI text; be consistent with existing terms (`المستودع`, `الخزينة`, `فاتورة`, `مرتجع`).

## Numbers, dates, currency

- Digits: the system normalizes to Latin digits (backend `DigitNormalizer`, dashboard `formatters.ts`). Display numbers with `formatLatinNumber`, dates with `formatLatinDate`/`formatLatinDateTime`.
- Money: `formatCurrencyAmount` from `currencyUtils.ts` with the record's currency; decimals by currency (`getCurrencyDecimals`, IQD 0). Do not glue a symbol manually.
- Dates shown in the tenant's time zone (Iraq UTC+3), stored in UTC.

## RTL / bidi

- The app sets `document.documentElement.dir` from the language. Layout uses logical Tailwind classes (`ms-`, `me-`, `ps-`, `pe-`, `text-start`, `start-0`).
- Always `dir="ltr"` (same Thmanyah Sans family, not a monospace font; see `design-system`): SKUs, barcodes, serials, invoice numbers, phone numbers, emails, URLs, amounts with signs.
- `dir="auto"` or `<bdi>` for user text that can mix scripts (`شاشة 65 بوصة QLED`).
- Icons that indicate direction (arrows, chevrons) flip in RTL; icons that don't (search, check) don't.
- Test both languages: no overflow, no clipped Arabic, no reversed parentheses or minus signs.

## Verification

- Switch to `ar` and `en`: no raw keys (`errors.ERR…`), no mixed languages, correct direction.
- Trigger each new error path and see the translated message in both languages.
- `grep` your diff for Arabic or English literals in JSX/Dart widgets; each must be a key.
