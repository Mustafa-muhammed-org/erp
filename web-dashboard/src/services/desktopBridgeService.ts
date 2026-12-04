/**
 * Desktop Hardware Bridge Service.
 * Interfaces directly with the C# WPF Desktop Host via Microsoft.Web.WebView2
 * Host Objects for completely silent ESC/POS printing and cash drawer kick.
 */

export interface DesktopPrintItem {
  name: string;
  quantity: number;
  unitPrice: number;
  totalPrice: number;
  unit?: string;
  sku?: string;
  shelfLocation?: string;
}

export interface DesktopReceiptPayload {
  printerName?: string;
  receiptType?: 'SALES_RECEIPT' | 'WAREHOUSE_PREP_SLIP';
  paperWidth?: '80mm' | '58mm';
  dailyPrepNumber?: string;
  branchName?: string;
  warehouseName?: string;
  companyName: string;
  companyPhone?: string;
  companyAddress?: string;
  invoiceNumber: string;
  invoiceDate: string;
  cashierName: string;
  customerName?: string;
  items: DesktopPrintItem[];
  subtotal: number;
  discount: number;
  tax: number;
  grandTotal: number;
  currency: string;
  paymentMethod: string;
  notes?: string;
  openDrawer?: boolean;
  cutPaper?: boolean;
  qrData?: string;
}

declare global {
  interface Window {
    __IS_WINDOWS_DESKTOP__?: boolean;
    __ZILOX_HOST_VERSION__?: string;
    chrome?: {
      webview?: {
        hostObjects?: {
          posPrinterBridge?: {
            GetInstalledPrinters: () => Promise<string>;
            GetDefaultPrinter: () => Promise<string>;
            KickCashDrawer: (printerName?: string) => Promise<boolean>;
            PrintReceipt: (json: string) => Promise<boolean>;
            PrintPrepSlip?: (json: string) => Promise<boolean>;
            PrintRawBytesBase64: (printerName: string, base64: string, docName?: string) => Promise<boolean>;
            TestPrint: (printerName?: string) => Promise<string>;
          };
        };
      };
    };
  }
}

export function isDesktopApp(): boolean {
  if (typeof window === 'undefined') return false;
  return Boolean(
    window.__IS_WINDOWS_DESKTOP__ || 
    window.chrome?.webview?.hostObjects?.posPrinterBridge
  );
}

export async function printReceiptNative(payload: DesktopReceiptPayload): Promise<boolean> {
  if (typeof window === 'undefined') return false;

  const bridge = window.chrome?.webview?.hostObjects?.posPrinterBridge;
  if (!bridge) {
    // Fallback to standard browser print
    window.print();
    return true;
  }

  try {
    const sanitizedPayload: DesktopReceiptPayload = {
      ...payload,
      invoiceDate: payload.invoiceDate
        ? payload.invoiceDate.replace(/[\u0660-\u0669\u06F0-\u06F9]/g, (ch) => {
            const c = ch.charCodeAt(0);
            return c >= 0x06f0 ? String.fromCharCode(48 + c - 0x06f0) : String.fromCharCode(48 + c - 0x0660);
          })
        : payload.invoiceDate,
    };
    const jsonStr = JSON.stringify(sanitizedPayload);
    const success = await bridge.PrintReceipt(jsonStr);
    return Boolean(success);
  } catch (err) {
    console.error('[DesktopBridge] Native print error, falling back to window.print():', err);
    window.print();
    return false;
  }
}

export async function kickDrawerNative(printerName?: string): Promise<boolean> {
  if (typeof window === 'undefined') return false;

  const bridge = window.chrome?.webview?.hostObjects?.posPrinterBridge;
  if (!bridge) return false;

  try {
    return await bridge.KickCashDrawer(printerName);
  } catch (err) {
    console.error('[DesktopBridge] Kick drawer error:', err);
    return false;
  }
}

export async function getInstalledPrintersNative(): Promise<string[]> {
  if (typeof window === 'undefined') return [];

  const bridge = window.chrome?.webview?.hostObjects?.posPrinterBridge;
  if (!bridge) return [];

  try {
    const json = await bridge.GetInstalledPrinters();
    return JSON.parse(json);
  } catch {
    return [];
  }
}

export async function testPrinterNative(printerName?: string): Promise<string> {
  if (typeof window === 'undefined') return 'Error: Not in Desktop Host';

  const bridge = window.chrome?.webview?.hostObjects?.posPrinterBridge;
  if (!bridge) return 'Error: Bridge not found';

  try {
    return await bridge.TestPrint(printerName);
  } catch (err: any) {
    return `Error: ${err?.message || err}`;
  }
}

function sanitizeLatinDigits(input?: string): string {
  if (!input) return '';
  return input.replace(/[\u0660-\u0669\u06F0-\u06F9]/g, (ch) => {
    const c = ch.charCodeAt(0);
    return c >= 0x06f0 ? String.fromCharCode(48 + c - 0x06f0) : String.fromCharCode(48 + c - 0x0660);
  });
}

function escapeHtml(raw?: string): string {
  if (!raw) return '';
  return raw
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export async function printPrepSlipNative(
  payload: DesktopReceiptPayload
): Promise<{ printed: boolean; error?: string }> {
  if (typeof window === 'undefined') {
    return { printed: false, error: 'NO_WINDOW' };
  }

  const bridge = window.chrome?.webview?.hostObjects?.posPrinterBridge;
  if (!bridge) {
    return { printed: false, error: 'NO_BRIDGE' };
  }

  try {
    const sanitizedPayload: DesktopReceiptPayload = {
      ...payload,
      receiptType: 'WAREHOUSE_PREP_SLIP',
      openDrawer: false,
      subtotal: 0,
      discount: 0,
      tax: 0,
      grandTotal: 0,
      invoiceDate: sanitizeLatinDigits(payload.invoiceDate),
      invoiceNumber: sanitizeLatinDigits(payload.invoiceNumber),
      dailyPrepNumber: sanitizeLatinDigits(payload.dailyPrepNumber)
    };
    const jsonStr = JSON.stringify(sanitizedPayload);
    const success = typeof bridge.PrintPrepSlip === 'function'
      ? await bridge.PrintPrepSlip(jsonStr)
      : await bridge.PrintReceipt(jsonStr);

    return success
      ? { printed: true }
      : { printed: false, error: 'PRINTER_RETURNED_FALSE' };
  } catch (err: any) {
    console.error('[DesktopBridge] Prep slip silent print error:', err);
    return { printed: false, error: err?.message || 'PRINT_EXCEPTION' };
  }
}

export function openPrepSlipPrintWindow(
  payload: DesktopReceiptPayload,
  lang: 'ar' | 'en' = 'ar'
): boolean {
  if (typeof window === 'undefined' || typeof document === 'undefined') return false;

  const isAr = lang === 'ar';
  const paperWidthMm = payload.paperWidth === '58mm' ? '58mm' : '80mm';
  const titleText = isAr ? 'وصل تجهيز بضاعة للمخزن' : 'Warehouse Preparation Slip';
  const prepNumLabel = isAr ? 'رقم التجهيز اليومي' : 'Daily Prep #';
  const invoiceLabel = isAr ? 'رقم الفاتورة' : 'Invoice #';
  const branchLabel = isAr ? 'الفرع' : 'Branch';
  const warehouseLabel = isAr ? 'المستودع' : 'Warehouse';
  const dateLabel = isAr ? 'التاريخ والوقت' : 'Date & Time';
  const cashierLabel = isAr ? 'الكاشير' : 'Cashier';
  const customerLabel = isAr ? 'العميل' : 'Customer';
  const itemHeader = isAr ? 'الصنف المطلوب تجهيزه' : 'Item';
  const qtyHeader = isAr ? 'الكمية' : 'Qty';
  const shelfLabel = isAr ? 'الرف' : 'Shelf';
  const notesHeader = isAr ? 'ملاحظات التجهيز' : 'Preparation Notes';

  const itemsHtml = (payload.items || [])
    .map((item) => {
      const metaParts: string[] = [];
      if (item.sku) metaParts.push(`SKU: ${escapeHtml(sanitizeLatinDigits(item.sku))}`);
      if (item.shelfLocation) metaParts.push(`${shelfLabel}: ${escapeHtml(item.shelfLocation)}`);
      const qtyStr = sanitizeLatinDigits(String(item.quantity));
      const unitStr = item.unit ? ` ${escapeHtml(item.unit)}` : '';
      return `
        <tr>
          <td class="item-col">
            <div class="item-name">[ ] ${escapeHtml(item.name)}</div>
            ${metaParts.length > 0 ? `<div class="item-meta">${metaParts.join(' • ')}</div>` : ''}
          </td>
          <td class="qty-col">${qtyStr}${unitStr}</td>
        </tr>
      `;
    })
    .join('');

  const html = `<!DOCTYPE html>
<html lang="${isAr ? 'ar' : 'en'}" dir="${isAr ? 'rtl' : 'ltr'}">
<head>
  <meta charset="utf-8" />
  <title>${escapeHtml(titleText)}</title>
  <style>
    @page { size: ${paperWidthMm} auto; margin: 3mm; }
    * { box-sizing: border-box; font-family: system-ui, -apple-system, 'Segoe UI', sans-serif; }
    body { margin: 0; padding: 6px; width: ${paperWidthMm}; color: #000; background: #fff; font-size: 11px; line-height: 1.4; }
    .center { text-align: center; }
    .header-title { font-size: 13px; font-weight: 800; margin-bottom: 4px; }
    .prep-badge { font-size: 18px; font-weight: 900; border: 2px solid #000; padding: 4px 10px; display: inline-block; border-radius: 6px; margin: 4px 0; }
    .company-name { font-size: 11px; font-weight: 700; margin-top: 2px; }
    .divider { border-top: 1px dashed #000; margin: 6px 0; }
    .meta-row { display: flex; justify-content: space-between; gap: 6px; font-size: 10px; margin-bottom: 2px; }
    .meta-val { font-weight: 700; direction: ltr; unicode-bidi: embed; }
    table { width: 100%; border-collapse: collapse; margin-top: 4px; }
    th { text-align: start; font-size: 10px; border-bottom: 1px solid #000; padding: 3px 0; }
    th.qty-col, td.qty-col { text-align: end; width: 52px; font-weight: 800; font-size: 12px; vertical-align: top; }
    td { padding: 5px 0; border-bottom: 1px dashed #ccc; vertical-align: top; }
    .item-name { font-weight: 700; font-size: 11.5px; }
    .item-meta { font-size: 9.5px; color: #333; margin-top: 2px; }
    .notes-box { margin-top: 6px; padding: 5px; border: 1px solid #000; font-size: 10.5px; }
  </style>
</head>
<body>
  <div class="center">
    <div class="header-title">${escapeHtml(titleText)}</div>
    ${payload.dailyPrepNumber ? `<div class="prep-badge">${escapeHtml(prepNumLabel)}: ${escapeHtml(sanitizeLatinDigits(payload.dailyPrepNumber))}</div>` : ''}
    ${payload.companyName ? `<div class="company-name">${escapeHtml(payload.companyName)}</div>` : ''}
  </div>
  <div class="divider"></div>
  ${payload.branchName ? `<div class="meta-row"><span>${escapeHtml(branchLabel)}:</span><strong>${escapeHtml(payload.branchName)}</strong></div>` : ''}
  ${payload.warehouseName ? `<div class="meta-row"><span>${escapeHtml(warehouseLabel)}:</span><strong>${escapeHtml(payload.warehouseName)}</strong></div>` : ''}
  <div class="meta-row"><span>${escapeHtml(invoiceLabel)}:</span><span class="meta-val">${escapeHtml(sanitizeLatinDigits(payload.invoiceNumber))}</span></div>
  <div class="meta-row"><span>${escapeHtml(dateLabel)}:</span><span class="meta-val">${escapeHtml(sanitizeLatinDigits(payload.invoiceDate))}</span></div>
  <div class="meta-row"><span>${escapeHtml(cashierLabel)}:</span><strong>${escapeHtml(payload.cashierName)}</strong></div>
  ${payload.customerName ? `<div class="meta-row"><span>${escapeHtml(customerLabel)}:</span><strong>${escapeHtml(payload.customerName)}</strong></div>` : ''}
  <div class="divider"></div>
  <table>
    <thead>
      <tr>
        <th>${escapeHtml(itemHeader)}</th>
        <th class="qty-col">${escapeHtml(qtyHeader)}</th>
      </tr>
    </thead>
    <tbody>${itemsHtml}</tbody>
  </table>
  ${payload.notes ? `<div class="notes-box"><strong>${escapeHtml(notesHeader)}:</strong> ${escapeHtml(payload.notes)}</div>` : ''}
</body>
</html>`;

  try {
    const iframe = document.createElement('iframe');
    iframe.style.position = 'fixed';
    iframe.style.right = '0';
    iframe.style.bottom = '0';
    iframe.style.width = '0';
    iframe.style.height = '0';
    iframe.style.border = '0';
    document.body.appendChild(iframe);

    const doc = iframe.contentWindow?.document;
    if (!doc) {
      document.body.removeChild(iframe);
      return false;
    }

    doc.open();
    doc.write(html);
    doc.close();

    setTimeout(() => {
      try {
        iframe.contentWindow?.focus();
        iframe.contentWindow?.print();
      } finally {
        setTimeout(() => {
          if (iframe.parentNode) iframe.parentNode.removeChild(iframe);
        }, 1200);
      }
    }, 150);
    return true;
  } catch (err) {
    console.error('[DesktopBridge] Browser prep slip print failed:', err);
    return false;
  }
}

