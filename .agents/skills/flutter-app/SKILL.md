---
name: flutter-app
description: Use for any change in mobile-app/ (Flutter, Windows desktop POS prototype). Describes its real state (simulated checkout, demo-product fallback, wrong API routes, hardcoded manager PINs, pub get failing on intl), the order in which to make it real, and the Dart rules for money, errors, state, localization, layout and hardware input.
---

# Flutter app (`mobile-app/`)

## Ground truth — it is a prototype

- ~3,500 lines. Entry `lib/main.dart`; screens `desktop_shell_screen.dart`, `desktop_pos_screen.dart`, `pos_checkout_view.dart`, `desktop_settings_screen.dart`; services `api_client.dart`, `barcode_scanner_service.dart`, `native_hardware_service.dart`; widget `manager_override_dialog.dart`; models in `lib/models/`.
- Target: Windows desktop (`windows/`, `window_manager`). See `README_WINDOWS_DESKTOP.md`.
- **Dependencies:** uses `flutter_riverpod` (one `StateNotifierProvider`) and `dio`. `provider` and `http` are declared but unused. `decimal` and `uuid` are declared.
- **`flutter pub get` fails:** `intl: ^0.19.0` conflicts with the version pinned by `flutter_localizations` in the installed SDK. Nothing can be analyzed or run until this is fixed.
- **API client** (`api_client.dart`): base URL `http://localhost:5055` (backend runs on 5000 locally), stored in `SharedPreferences`. Calls `/api/v1/inventory/products` and `/api/v1/pos/checkout`, which don't exist. Check the real routes in `backend/Controllers` (`ProductsController` is `api/[controller]` → `/api/products`; checkout is `/api/pos/checkout`). Errors are caught with `catch (_) {}` and it **falls back to hardcoded demo products**.
- **Checkout is simulated:** `PosCheckoutController` waits 600 ms and returns success. No sale reaches the server. It uses `double totalAmount`.
- **Manager override:** `manager_override_dialog.dart` accepts fixed PINs `1234` and `8899` with names and discount limits in code (security finding).
- **Localization:** `l10n.yaml` with template `lib/l10n/app_ar.arb` only (no English ARB); many strings are hardcoded Arabic in widgets.

## Order of work to make it real

Do these as separate, confirmed tasks, in this order. Do not build features on top of the prototype before step 4.

1. Fix dependency resolution (`intl` version compatible with the SDK's `flutter_localizations`), get `flutter analyze` to run, record the baseline.
2. Point the client at the real backend: configurable base URL with no hardcoded host, correct routes, `Authorization: Bearer` from a real login, no identity headers.
3. Remove the demo-product fallback and the swallowed errors; show error and empty states.
4. Replace the simulated checkout with the real `POST /api/pos/checkout` contract (see `sales-pos-flow`), sending product ids, quantities, payments and an `Idempotency-Key` (uuid per sale attempt, reused on retry). Print only after success.
5. Replace fixed PINs with the server-verified manager approval flow (see `tenancy-auth-security`).
6. Add `app_en.arb` and move hardcoded strings to ARB keys.
7. Offline selling is a separately designed feature (durable local queue, idempotency keys, per-device numbering, conflict reporting). It is not a fallback and must not be added ad hoc.

## Rules

1. **Money and quantities use `Decimal`** (package `decimal`), never `double`. Parse API amounts from strings; send amounts as strings. Display through `intl` `NumberFormat` with the currency's decimals (IQD 0).
2. **No `catch (_) {}`** and no `catch (e) { return fakeData; }`. Catch `DioException`, map the response `errorCode` to a localized message, and surface it in the UI state (`AsyncValue.error`).
3. **No simulated success.** No `Future.delayed` standing in for an API call in shipped code.
4. **No demo data, PINs, names or credentials** in code.
5. **State:** Riverpod only. Do not add `provider` usage; remove the unused dependency when you touch `pubspec.yaml` for another reason (say so in the report).
6. **One HTTP client:** `dio` with a single configured instance (base URL, auth interceptor, timeouts). Remove `http` when convenient, not as a drive-by.
7. **Localization:** every user-facing string in `app_ar.arb` and `app_en.arb` (once it exists), accessed through generated `AppLocalizations`. `strict-metadata: true` is on, so add `@key` descriptions.
8. **Layout for large IQD numbers:** no fixed `SizedBox(width: …)` around amounts; use `Flexible`/`Expanded`/`FittedBox`. Input screens use `resizeToAvoidBottomInset: true` and scroll.
9. **Barcode input (HID scanners):** capture key events globally (`HardwareKeyboard`/`Focus`), accumulate characters arriving faster than a human types, and submit on the scanner suffix (Enter/Tab). Do not require a focused text field. Keep the thresholds configurable.
10. **Visual identity:** one `ThemeData` (light and dark) built from the `design-system` skill §12: brand primary `#6000FF`, the same surfaces, the Thmanyah Sans font bundled as an asset, and the same radii and status-tint pattern. No colors or text styles defined inside individual widgets.
11. **Desktop shortcuts** (if implemented): define them in one place, show them in the UI, and make them configurable; do not hardcode conflicting function keys across screens.

## Verification

- `flutter pub get` and `flutter analyze`: no new issues vs baseline in touched files.
- `flutter test` for any pricing/model logic you add.
- Run on Windows (`flutter run -d windows`; only the `windows/` platform is configured) against the local backend: real login, real product list, real checkout visible in the backend database, error shown when the backend is stopped.
- State clearly what you could not run (e.g. Windows printer hardware).
