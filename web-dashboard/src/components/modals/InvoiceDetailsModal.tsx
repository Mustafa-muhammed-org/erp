import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { X, Printer, FileText, MessageCircle, AlertCircle } from '@/components/shared/icons';
import { SalesInvoice } from '../../types/warehouse';
import { useSettings } from '../../context/settings-context';
import { getStoredAuthSession } from '../../services/storageService';
import { getStoredJwtToken } from '../../lib/api-client';
import { ModalBackdropPortal } from '../ui/dialog';
import { getTranslation } from '../../lib/i18n';
import { formatInvoiceWhatsAppMessage, openWhatsAppShare } from '../../utils/whatsappUtils';
import { toast } from 'sonner';
import InvoiceSheet, { InvoiceWarrantySerial } from '../invoices/InvoiceSheet';
import invoiceSheetCss from '../invoices/invoiceSheet.css?raw';
import fontRegular from '../../assets/fonts/thmanyah-sans-regular.woff2';
import fontMedium from '../../assets/fonts/thmanyah-sans-medium.woff2';
import fontBold from '../../assets/fonts/thmanyah-sans-bold.woff2';
import fontBlack from '../../assets/fonts/thmanyah-sans-black.woff2';

interface InvoiceDetailsModalProps {
  invoice: SalesInvoice | null;
  isOpen: boolean;
  onClose: () => void;
  lang: 'en' | 'ar';
}

const SHEET_WIDTH = 794;

interface SerialDto {
  serialNumber: string;
  productName: string;
  salesInvoiceId?: string | null;
  salesInvoiceNumber?: string | null;
  warrantyMonths: number;
  warrantyEndDate?: string | null;
}

function printFontFaces(): string {
  const face = (weight: string, url: string) =>
    `@font-face{font-family:'Thmanyah Sans';font-weight:${weight};font-display:block;src:url('${new URL(url, window.location.href).href}') format('woff2');}`;
  return [face('300 400', fontRegular), face('500', fontMedium), face('600 700', fontBold), face('800 900', fontBlack)].join('\n');
}

export default function InvoiceDetailsModal({
  invoice,
  isOpen,
  onClose,
  lang
}: InvoiceDetailsModalProps) {
  const { settings, formatMoney } = useSettings();
  const sheetRef = useRef<HTMLDivElement>(null);
  const previewRef = useRef<HTMLDivElement>(null);
  const [previewZoom, setPreviewZoom] = useState(1);
  const [serialResult, setSerialResult] = useState<{ key: string; serials: InvoiceWarrantySerial[]; failed: boolean }>({
    key: '',
    serials: [],
    failed: false,
  });

  const invoiceId = isOpen && invoice ? invoice.id : '';
  const invoiceNo = isOpen && invoice ? invoice.invoiceNo : '';
  const invoiceKey = invoiceId ? `${invoiceId}|${invoiceNo}` : '';

  // Warranty serial numbers sold on this invoice (serial tracking API). Failure is shown, never hidden.
  const hasToken = Boolean(getStoredJwtToken());
  useEffect(() => {
    if (!invoiceKey) return;
    const token = getStoredJwtToken();
    if (!token) return; // rendered as a load failure below
    const controller = new AbortController();
    fetch(`/api/serial-tracking?query=${encodeURIComponent(invoiceNo)}&limit=200`, {
      headers: { Authorization: `Bearer ${token}` },
      signal: controller.signal,
    })
      .then(async (res) => {
        if (!res.ok) throw new Error(`HTTP_${res.status}`);
        const body = await res.json();
        const rows: SerialDto[] = Array.isArray(body?.data) ? body.data : [];
        const matching = rows
          .filter((r) => (r.salesInvoiceNumber === invoiceNo || r.salesInvoiceId === invoiceId) && r.warrantyMonths > 0)
          .map((r) => ({
            serialNumber: r.serialNumber,
            productName: r.productName,
            warrantyEndDate: r.warrantyEndDate || undefined,
          }));
        setSerialResult({ key: invoiceKey, serials: matching, failed: false });
      })
      .catch((err: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Failed to load warranty serials for invoice', invoiceNo, err);
        setSerialResult({ key: invoiceKey, serials: [], failed: true });
      });
    return () => controller.abort();
  }, [invoiceKey, invoiceId, invoiceNo]);

  const serialsForInvoice = serialResult.key === invoiceKey ? serialResult : null;
  const serials = serialsForInvoice?.serials ?? [];
  const serialLoadFailed = Boolean(invoiceKey) && (!hasToken || Boolean(serialsForInvoice?.failed));

  // Scale the fixed-width A4 sheet to fit the modal on screen (printing always uses full size).
  useLayoutEffect(() => {
    const el = previewRef.current;
    if (!el) return;
    const update = () => setPreviewZoom(Math.min(1, Math.max(0.3, (el.clientWidth - 16) / SHEET_WIDTH)));
    update();
    const observer = new ResizeObserver(update);
    observer.observe(el);
    return () => observer.disconnect();
  }, [invoiceKey]);

  if (!isOpen || !invoice) return null;
  const isAr = lang === 'ar';
  const session = getStoredAuthSession();
  const tenantDisplayName = session?.tenantName || settings?.organizationName || 'ZiloX ERP';
  const returnPolicyDays = Number.isInteger(settings.returnPolicyDays) ? Number(settings.returnPolicyDays) : 0;

  const handlePrintA4 = () => {
    const sheet = sheetRef.current;
    if (!sheet) return;

    const iframe = document.createElement('iframe');
    iframe.setAttribute('aria-hidden', 'true');
    iframe.style.position = 'fixed';
    iframe.style.insetInlineEnd = '0';
    iframe.style.bottom = '0';
    iframe.style.width = '0';
    iframe.style.height = '0';
    iframe.style.border = '0';
    document.body.appendChild(iframe);

    const win = iframe.contentWindow;
    const doc = win?.document;
    if (!win || !doc) {
      iframe.remove();
      toast.error(getTranslation(lang, 'invoiceSheet.modal.printUnavailable'));
      return;
    }

    doc.open();
    doc.write(`<!DOCTYPE html><html lang="${lang}" dir="${isAr ? 'rtl' : 'ltr'}"><head><meta charset="utf-8">
<title>${invoice.invoiceNo}</title>
<style>${printFontFaces()}
@page { size: A4 portrait; margin: 0; }
html, body { margin: 0; padding: 0; background: #ffffff; }
${invoiceSheetCss}
.inv-sheet { width: 210mm; min-height: 297mm; }
</style></head><body>${sheet.outerHTML}</body></html>`);
    doc.close();

    const cleanup = () => setTimeout(() => iframe.remove(), 1000);
    win.document.fonts.ready.then(() => {
      win.focus();
      win.print();
      cleanup();
    });
  };

  const handleSendWhatsApp = () => {
    const total = Number(invoice.total || 0);
    const paid = invoice.status === 'paid' ? total : 0;
    const remaining = Math.max(0, total - paid);
    const itemsSummary = invoice.items && invoice.items.length > 0
      ? invoice.items.slice(0, 4).map(it => `${isAr ? it.nameAr : (it.nameEn || it.nameAr)} x${it.quantity}`).join('، ')
      : undefined;

    const msg = formatInvoiceWhatsAppMessage({
      lang,
      storeName: tenantDisplayName,
      invoiceNo: invoice.invoiceNo,
      customerName: invoice.customerName,
      itemsSummary,
      itemsCount: invoice.itemsCount,
      totalAmountFormatted: formatMoney(total),
      paidAmountFormatted: formatMoney(paid),
      remainingAmountFormatted: formatMoney(remaining),
    });
    openWhatsAppShare(invoice.customerPhone, msg);
    toast.success(getTranslation(lang, 'whatsapp.openedToast'));
  };

  const statusColor = 
    invoice.status === 'paid' ? 'status-active' :
    invoice.status === 'pending' ? 'status-pending' : 'status-danger';

  return (
    <ModalBackdropPortal onClose={onClose} dir={isAr ? 'rtl' : 'ltr'}>
      <div 
        className="invoice-modal-content glass-panel" 
        onClick={(e) => e.stopPropagation()}
      >
        {/* Modal Top Bar */}
        <div className="invoice-modal-topbar">
          <div className="invoice-topbar-left">
            <div className="invoice-icon-badge">
              <FileText size={22} />
            </div>
            <div>
              <div className="invoice-header-meta">
                <span className="inv-code-tag">{invoice.invoiceNo}</span>
                <span className={`status-pill ${statusColor}`}>
                  <span className="status-dot"></span>
                  <span>{isAr ? (invoice.status === 'paid' ? 'مسددة بالكامل' : invoice.status === 'pending' ? 'بانتظار السداد' : 'آجل / ذمة') : invoice.status.toUpperCase()}</span>
                </span>
                <span className="payment-method-chip">
                  {isAr 
                    ? (invoice.paymentMethod === 'cash'
                        ? 'نقداً'
                        : invoice.paymentMethod === 'card'
                        ? 'بطاقة إلكترونية'
                        : invoice.paymentMethod === 'zain_cash'
                        ? 'زين كاش'
                        : invoice.paymentMethod === 'qi_card'
                        ? 'كي كارد'
                        : 'آجل')
                    : (invoice.paymentMethod === 'cash'
                        ? 'Cash'
                        : invoice.paymentMethod === 'card'
                        ? 'Card'
                        : invoice.paymentMethod === 'zain_cash'
                        ? 'ZainCash'
                        : invoice.paymentMethod === 'qi_card'
                        ? 'QiCard'
                        : 'Credit')}
                </span>
                {invoice.dispenseMode && (
                  <span 
                    className="payment-method-chip"
                    style={{
                      background: invoice.dispenseMode === 'WAREHOUSE_DISPATCH' ? '#eff6ff' : '#f0fdf4',
                      color: invoice.dispenseMode === 'WAREHOUSE_DISPATCH' ? '#1d4ed8' : '#15803d',
                      borderColor: invoice.dispenseMode === 'WAREHOUSE_DISPATCH' ? '#bfdbfe' : '#bbf7d0'
                    }}
                  >
                    {invoice.dispenseMode === 'WAREHOUSE_DISPATCH'
                      ? (isAr ? 'تجهيز مستودع' : 'Warehouse Dispatch')
                      : (isAr ? 'صرف مباشر' : 'Direct In-Store')}
                  </span>
                )}
              </div>
              <h3 className="invoice-modal-title">
                {isAr ? `فاتورة مبيعات ضريبية — ${invoice.customerName}` : `Tax Sales Invoice — ${invoice.customerName}`}
              </h3>
            </div>
          </div>

          <div className="invoice-topbar-actions">
            <button
              type="button"
              className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-emerald-500/40 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 text-xs font-bold hover:bg-emerald-500/20 transition-colors cursor-pointer"
              onClick={handleSendWhatsApp}
            >
              <MessageCircle size={15} />
              <span>{getTranslation(lang, 'whatsapp.sendBtn')}</span>
            </button>
            <button 
              type="button" 
              className="btn-print-invoice"
              onClick={handlePrintA4}
            >
              <Printer size={16} />
              <span>{isAr ? 'طباعة الفاتورة' : 'Print Invoice'}</span>
            </button>
            <button 
              type="button" 
              className="icon-circle-btn scanner-close-btn" 
              onClick={onClose}
              aria-label="Close"
            >
              <X size={18} />
            </button>
          </div>
        </div>

        {/* Invoice sheet (same markup is printed) */}
        {serialLoadFailed && (
          <div className="mx-4 mt-3 flex items-start gap-2 rounded-xl border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs font-semibold text-amber-700 dark:text-amber-300">
            <AlertCircle size={14} className="mt-0.5 shrink-0" />
            <span>{getTranslation(lang, 'invoiceSheet.modal.warrantyLoadFailed')}</span>
          </div>
        )}
        <div ref={previewRef} className="invoice-sheet-container">
          <div style={{ zoom: previewZoom, width: SHEET_WIDTH, marginInline: 'auto' }}>
            <InvoiceSheet
              ref={sheetRef}
              invoice={invoice}
              lang={lang}
              shop={{
                name: tenantDisplayName,
                address: settings.address || undefined,
                phone: settings.phone || undefined,
                logoUrl: settings.logoUrl || undefined,
              }}
              currency={settings.baseCurrency || 'IQD'}
              returnPolicyDays={returnPolicyDays}
              warrantySerials={serials}
            />
          </div>
        </div>

        {/* Modal Actions Footer */}
        <div className="invoice-modal-footer">
          <div className="invoice-footer-left">
            <span className="inv-notice-text">
              {isAr ? 'تعتبر هذه الفاتورة وثيقة محاسبية وضريبية رسمية تثبت صرف واستلام البضائع من المستودع' : 'Official accounting and tax document proving delivery and receipt of goods'}
            </span>
          </div>

          <div className="invoice-footer-buttons">
            <button type="button" className="btn-add-primary" onClick={handlePrintA4}>
              <Printer size={16} />
              <span>{isAr ? 'طباعة رسمية A4' : 'Print A4 Invoice'}</span>
            </button>
            <button type="button" className="btn-secondary-flat" onClick={onClose}>
              {isAr ? 'إغلاق النافذة' : 'Close'}
            </button>
          </div>
        </div>
      </div>
    </ModalBackdropPortal>
  );
}
