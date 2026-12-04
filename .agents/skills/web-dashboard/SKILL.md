---
name: web-dashboard
description: Use for any change in web-dashboard/ (Vite + React 19 + TypeScript + Tailwind 3). Describes the real structure (no router, no query library, App.tsx state navigation, storageService.ts as a local database, api-client.ts), the rules for data fetching, errors, local storage, hooks, styling, RTL and numbers, the current lint baseline, and the dead Next.js leftovers to ignore.
---

# Web dashboard (Vite + React 19)

## Ground truth

- **Stack:** Vite 8, React 19, TypeScript 6 (`strict` **off**), Tailwind CSS **3**, Hugeicons through `@/components/shared/icons`, `sonner` toasts, Radix primitives + `class-variance-authority` + `clsx` + `tailwind-merge` v2 (`cn()` in `src/lib/utils.ts`), `motion` for layout animations. **Not** Next.js, **no** router, **no** TanStack Query, **no** form library. See `design-system` §11 for what is migrated.
- **Ignore `src/app/`** (`(marketing)`, `(saas-admin)`, `(tenant-erp)`) and `src/middleware.ts`: Next.js leftovers, not used by the Vite app.
- **Navigation:** `src/App.tsx` (~2,900 lines) holds `activeNav` state and renders a view from `src/components/views/*View.tsx`. `Sidebar.tsx` triggers `onNavigate(navId)`.
- **Data:**
  - `src/services/storageService.ts` (~5,000 lines) is the local database for many screens: collections in `localStorage` keyed `zilox_tenant_{slug}_{name}` (`getScopedKey`). Sales, purchases, returns, loyalty, treasury and installment logic is duplicated here.
  - Other `src/services/*Service.ts` files call the API, some with local fallbacks.
  - `src/lib/api-client.ts`: `getTenantAuthHeaders()`, `apiClient.get/post/put/delete` (returns `res.json()` without checking status), `extractErrorMessage()`. It sends `X-Tenant-*` and `X-Platform-SuperAdmin` headers — security finding S2; do not extend this.
  - 107 raw `fetch('/api…')` calls across 41 files.
- **Auth/session:** `src/hooks/useAuth.ts`, token in four `localStorage` keys. `src/hooks/usePermissions.ts` for UI permission checks.
- **Settings and language:** `src/context/settings-context.tsx` — `useSettings()` (`effectiveLanguage`, `isAr`; the provider sets `document.documentElement.dir`), `useCompanyFinancialSettings()` (currency).
- **i18n:** `src/lib/i18n.ts` `getTranslation(locale, key, fallback?)` over `src/locales/{ar,en}.json` plus namespaces `common`, `inventory`, `errors` in `src/locales/{ar,en}/*.json`. See `i18n-errors`.
- **Formatting:** `src/lib/formatters.ts` (`formatLatinNumber`, `formatLatinDate`, `toLatinDigits`, …), `src/lib/currencyUtils.ts` (`formatCurrencyAmount`, `getCurrencyDecimals`, `buildCurrencyConfig`).
- **Desktop bridge:** `src/services/desktopBridgeService.ts` talks to the WPF host (`window.chrome.webview.hostObjects.posPrinterBridge`).
- **Baseline:** `npm --prefix web-dashboard run lint` → 47 errors (all `react-hooks(rules-of-hooks)`), 614 warnings (2026-12-05; CI enforces `scripts/ci/baselines.json`). `npm --prefix web-dashboard run build` passes. One JS bundle of ~3.8 MB.

## Rules

### Data and the server
1. **No new business data in `localStorage`.** Allowed in `localStorage`: auth token, UI preferences (language, theme, collapsed panels). Not allowed: products, invoices, stock, money, customers, users, settings that the server owns.
2. **No new "write locally, sync later" code**, and no new fallback to local data when a request fails. On failure, show the error.
3. **Check the HTTP status.** Every call: `const res = await fetch(…)`; if `!res.ok`, parse `{ errorCode }` and show the translated error; only then use the body. Do not use `apiClient.*` for new code unless you first make it check `res.ok` (that would be its own change).
4. **Use server ids** (`Guid`). Never send local ids like `PRD-1234` / `WH-01` to the API.
5. **Do not send identity headers.** New code sends only `Authorization: Bearer <token>` and `Content-Type`. Tenant comes from the token on the server.
6. **When a task touches a screen that is local-only** (audit §1.3 table), say so in the plan. Moving a screen to the server is its own task: API first, then the screen reads/writes the API, then the local code for that collection is removed — never both at once with silent merging.

### Mutations and feedback
7. Disable the submit button while the request is in flight; prevent double-submit.
8. Show success (`toast.success`) **only after** a 2xx response. On error show `toast.error` with the translated `errorCode`. Never both, never success first.
9. After a successful mutation, refetch or update state from the **server response**, not from what you sent.
10. No `catch {}` / `.catch(() => {})`. A `catch` shows the error (or rethrows). Network errors show a "cannot reach server" message.

### React
11. **Rules of Hooks:** every hook runs on every render, before any early `return`. Never put a hook after `if (!isOpen) return null;` — move the condition below the hooks. (This is the cause of all 47 current lint errors; do not add more, and fix them in files you substantially edit.)
12. Do not call `setState` synchronously inside `useEffect` to derive values; compute during render or with `useMemo`.
13. Keep new components small and in their feature folder (`components/<area>/`). Do not grow `App.tsx` or `storageService.ts`.
14. No `any` in new code; type API responses with interfaces in `src/types/`.

### Styling, RTL, numbers
15. **Visual design follows the `design-system` skill** (the identity the ERP shares with Inbex: Electric Indigo `#6000FF`, Thmanyah Sans, shadcn components, Hugeicons, the shared motion language). Load it for any UI work. Use the semantic tokens defined in `web-dashboard/tailwind.config.ts` and `src/index.css` (`bg-background`, `bg-card`, `text-foreground`, `border-border`, `bg-primary`, …). No raw hex colors, no Tailwind default `indigo`/`violet` in place of the brand color, no ad-hoc palettes in new code.
16. Use logical properties for RTL: `ms-/me-`, `ps-/pe-`, `start-/end-`, `text-start/text-end`, `rounded-s/e`. Never `ml-/mr-/pl-/pr-/left-/right-/text-left/text-right` for layout that must flip.
17. Numbers, money and dates go through `formatters.ts` / `currencyUtils.ts`. Codes, SKUs, barcodes, phone numbers and amounts render with `dir="ltr"`; mixed-language names use `dir="auto"` or `<bdi>`.
18. Currency is always explicit (from the record or company settings). Never infer it from the amount and never hardcode an exchange rate.
19. Containers grow with their content (no fixed widths for text or amounts); large IQD amounts must not overflow.
20. Modals: solid background (`bg-card`), dark overlay, focus trapped, Escape closes, visible Cancel button. Once the shared shadcn components exist here (`design-system` §11), use `@/components/ui/dialog` instead of building modals.

### Text
21. Every user-visible string goes through `getTranslation` with keys in **both** `ar` and `en`. No `isAr ? '…' : '…'` in new code (there are ~2,700 legacy ones — don't add more). See `i18n-errors`.

## Correct mutation pattern

```tsx
const { effectiveLanguage: lang } = useSettings();
const [saving, setSaving] = useState(false);

async function handleSave() {
  if (saving) return;
  setSaving(true);
  try {
    const res = await fetch('/api/warehouses', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${getStoredJwtToken()}` },
      body: JSON.stringify(payload),
    });
    const body = await res.json().catch(() => null);   // non-JSON body → handled as an error below
    if (!res.ok) {
      const domain = body?.domain ?? 'COMMON';
      const code = body?.errorCode ?? 'ERR_UNKNOWN';
      toast.error(getTranslation(lang, `errors.ERR.${domain}.${code}`,
        getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN')));
      return;
    }
    setWarehouses(prev => [...prev, body.data]);          // from the server response
    toast.success(getTranslation(lang, 'warehouses.created'));
  } catch {
    toast.error(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));  // shown, not swallowed
  } finally {
    setSaving(false);
  }
}
```

Error translations live in `src/locales/{ar,en}/errors.json` under `ERR.<DOMAIN>.<CODE>` (for example `errors.ERR.AUTH.ERR_INVALID_CREDENTIALS`). The `COMMON` group with `ERR_UNKNOWN` and `ERR_NETWORK` does not exist yet. Add it, in both languages, the first time you need it. See `i18n-errors`.

## Verification

- `npm --prefix web-dashboard run build` passes; lint numbers not worse; `npx oxlint <touched files>` clean.
- In the browser: action works, request visible in Network with 2xx, **reload keeps the change**, backend stopped → error shown and nothing saved locally, both languages render without raw keys, RTL layout correct.
