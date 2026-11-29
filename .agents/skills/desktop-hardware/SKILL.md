---
name: desktop-hardware
description: Use for desktop-host/ (WPF + WebView2 shell, printer bridge, local web server, embedded backend process, RSA licensing), desktop-electron/, and any receipt printing, cash drawer, label/ZPL printing or barcode scanner work in any app. Describes the real bridge API between the dashboard and the WPF host, the ESC/POS facts, the Arabic printing problem, licensing key handling, and how to verify hardware changes.
---

# Desktop host and hardware

## Ground truth

**`desktop-host/` (WPF, .NET, Windows only)** — the most complete desktop solution.
- `MainWindow.xaml.cs`: hosts the dashboard in WebView2 and exposes `PosPrinterBridge` to JavaScript with `AddHostObjectToScript("posPrinterBridge", …)`.
- `Services/PosPrinterBridge.cs`: `GetInstalledPrinters()`, `GetDefaultPrinter()`, `KickCashDrawer(printerName?)`, `PrintReceipt(receiptJson)`, `PrintRawBytesBase64(printerName, base64, docName)`, `TestPrint(printerName?)`. Builds ESC/POS bytes: init `1B 40`, align `1B 61 n`, bold `1B 45 n`, size `1D 21 n`, full cut `1D 56 00`, drawer kick `1B 70 00 19 FA`, feed `1B 64 03`.
- `Services/RawPrinterHelper.cs`: sends raw bytes to a Windows printer spooler queue (no dialog).
- `Services/LocalWebServer.cs`: serves the built dashboard (WebView2 virtual host `app.zilox.local` or `HttpListener` on port 5054).
- `Services/BackendProcessManager.cs`: starts the bundled backend.
- `Services/LicensingService.cs` + `HardwareIdService.cs`: RSA-signed license bound to hardware id. `tools/LicenseGenerator/` signs licenses — **its private key is committed under `tools/LicenseGenerator/keys/`** (security finding: the key must be treated as compromised and rotated).

**Dashboard side** — `web-dashboard/src/services/desktopBridgeService.ts` calls `window.chrome.webview.hostObjects.posPrinterBridge.*`. In a normal browser the bridge does not exist.

**`desktop-electron/`** — 47-line prototype loading an old build via `file://` with `webSecurity: false`. Not maintained; do not extend it without a decision.

**Arabic on receipts (known problem)** — `PosPrinterBridge` writes Arabic text as raw UTF-8 bytes. Most ESC/POS thermal printers do not render UTF-8 Arabic (letters come out as garbage or unshaped and left-to-right).

## Rules

1. **The bridge API is a contract.** Changing a method name or parameter in `PosPrinterBridge` requires the matching change in `desktopBridgeService.ts` in the same change. Prefer adding a new method over changing an existing one.
2. **Feature-detect the bridge** in the dashboard. When it is absent (browser), show that silent printing is unavailable and offer the browser print path — never pretend a print succeeded.
3. **Report real results.** Bridge methods return success/failure and an error code/message; the UI shows printer errors (offline, not found, out of paper if detectable). No swallowed exceptions in the host.
4. **Print after the sale is confirmed** by the server (see `sales-pos-flow`). Kick the cash drawer only for cash payments, after confirmation.
5. **Arabic printing:** render Arabic lines to a monochrome bitmap using the brand typeface Thmanyah Sans (see `design-system` §12) — shaped, right-to-left, sized for 58 mm = 384 dots or 80 mm = 576 dots) and send it as a raster image (`GS v 0`), or use a printer code page only after confirming the specific model supports shaped Arabic. Do not claim Arabic printing works without a printed test.
6. **Receipt content** comes from the server's saved invoice (number, lines, totals, tax, payments, change), not recomputed in the host.
7. **Labels (ZPL)** for shelves/products: generate ZPL on the server or dashboard from saved data; Code 128 for SKUs; Arabic on Zebra printers needs a font that is installed on the printer — verify with a real print.
8. **Barcode scanners** in HID keyboard mode: global key capture, detect bursts faster than human typing, submit on the configured suffix (Enter/Tab). Thresholds are configurable per device, not hardcoded.
9. **Licensing:** the private signing key never lives in the repository, the app, or CI logs. Generating licenses happens offline with the key from a secure location. Do not weaken license checks to "fix" activation problems — find the cause (clock, hardware id change, encoding).
10. **Electron:** if it is ever revived, `webSecurity: true`, `contextIsolation: true`, `nodeIntegration: false`, load the real build over a custom protocol, and a preload script with a minimal API.

## Verification

- Build: `dotnet build desktop-host/DesktopHost.csproj` on Windows.
- A real print on the target printer model (58 mm and 80 mm if both are supported): Arabic readable and right-to-left, totals correct, paper cut, drawer opens only for cash.
- Browser (no bridge): the dashboard shows the fallback and no false "printed" message.
- If you cannot access Windows or the printer, say so explicitly; hardware changes are "not verified" until printed.
