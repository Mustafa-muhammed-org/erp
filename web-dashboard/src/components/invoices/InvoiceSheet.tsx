import { forwardRef } from 'react';
import QrCodeSvg from '../QrCodeSvg';
import { SalesInvoice } from '../../types/warehouse';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDate, formatLatinTime } from '../../lib/formatters';
import { getCurrencyDecimals, getCurrencySymbol } from '../../lib/currencyUtils';
import './invoiceSheet.css';

/** A sold unit with an active warranty, from the serial tracking API. */
export interface InvoiceWarrantySerial {
  serialNumber: string;
  productName: string;
  warrantyEndDate?: string;
}

export interface InvoiceSheetShop {
  name: string;
  address?: string;
  phone?: string;
  logoUrl?: string;
}

interface InvoiceSheetProps {
  invoice: SalesInvoice;
  lang: 'ar' | 'en';
  shop: InvoiceSheetShop;
  currency: string;
  /** Shop return period in days (company settings). 0 = final sale. */
  returnPolicyDays: number;
  warrantySerials: InvoiceWarrantySerial[];
  /**
   * Amount actually paid for this invoice, when the server provides it.
   * When absent it is derived from the status: paid = full total, credit/pending = 0.
   */
  paidAmount?: number;
}

type PaymentState = 'paid' | 'partial' | 'unpaid' | 'refunded';
type BottomKind = 'warranty' | 'exchange' | 'final';

const WALK_IN_NAMES = ['عميل نقدي', 'زبون نقدي', 'walk-in customer', 'cash customer'];
const MAX_WARRANTY_SERIALS = 6;
const SHOP_TIME_ZONE = 'Asia/Baghdad';

/** Letter for the logo tile: skips the Arabic definite article (النخبة → ن). */
function logoInitial(name: string): string {
  const first = name.trim().split(/\s+/)[0] || '';
  const stem = first.length > 3 && first.startsWith('ال') ? first.slice(2) : first;
  return stem.charAt(0) || '•';
}

function fill(text: string, vars: Record<string, string | number>): string {
  return Object.entries(vars).reduce((acc, [k, v]) => acc.split(`{${k}}`).join(String(v)), text);
}

/** Digits at the end of the invoice number without leading zeros: INV-2026-000184 → 184. */
function shortInvoiceNumber(invoiceNo: string): string {
  const m = invoiceNo.match(/(\d+)\D*$/);
  if (!m) return '';
  const trimmed = m[1].replace(/^0+/, '');
  return trimmed.slice(-4) || '0';
}

/** Numeric date with no locale direction marks, safe inside LTR runs: 11/12/2026 or 12/2027. */
function numericDate(value: Date | string, withDay: boolean): string {
  const d = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(d.getTime())) return '';
  return new Intl.DateTimeFormat('en-GB', {
    ...(withDay ? { day: '2-digit' as const } : {}),
    month: '2-digit',
    year: 'numeric',
    timeZone: SHOP_TIME_ZONE,
  }).format(d);
}

function addDays(value: string, days: number): Date | null {
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return null;
  d.setDate(d.getDate() + days);
  return d;
}

const InvoiceSheet = forwardRef<HTMLDivElement, InvoiceSheetProps>(function InvoiceSheet(
  { invoice, lang, shop, currency, returnPolicyDays, warrantySerials, paidAmount },
  ref
) {
  const t = (key: string, vars?: Record<string, string | number>) => {
    const text = getTranslation(lang, `invoiceSheet.${key}`);
    return vars ? fill(text, vars) : text;
  };

  const decimals = getCurrencyDecimals(currency);
  const symbol = getCurrencySymbol(currency, lang === 'ar');
  const num = (amount: number) =>
    (Number(amount) || 0).toLocaleString('en-US', {
      numberingSystem: 'latn',
      minimumFractionDigits: decimals,
      maximumFractionDigits: decimals,
    });

  const total = Number(invoice.total) || 0;
  const subtotal = Number(invoice.subtotal) || 0;
  const discount = Number(invoice.discount) || 0;
  const tax = Number(invoice.tax) || 0;

  const paid =
    typeof paidAmount === 'number'
      ? paidAmount
      : invoice.status === 'paid' || invoice.status === 'refunded'
        ? total
        : 0;
  const remaining = total - paid;
  const state: PaymentState =
    invoice.status === 'refunded' ? 'refunded' : remaining <= 0 ? 'paid' : paid > 0 ? 'partial' : 'unpaid';

  const bottom: BottomKind = warrantySerials.length > 0 ? 'warranty' : returnPolicyDays > 0 ? 'exchange' : 'final';

  const issuedAt = invoice.createdAt || invoice.date;
  // Day and time are shown in the shop's time zone (Iraq), whatever the viewer's device is set to.
  const dateText = formatLatinDate(issuedAt, lang, { day: 'numeric', month: 'long', year: 'numeric', timeZone: SHOP_TIME_ZONE });
  const timeText = invoice.createdAt
    ? formatLatinTime(invoice.createdAt, lang, { hour: 'numeric', minute: '2-digit', second: undefined, timeZone: SHOP_TIME_ZONE })
    : '';
  const methodText = t(`payment.${invoice.paymentMethod || 'cash'}`);

  const customerName = (invoice.customerName || '').trim();
  const isWalkIn = !customerName || WALK_IN_NAMES.includes(customerName.toLowerCase());
  const firstName = isWalkIn ? '' : customerName.split(/\s+/)[0];

  const items = invoice.items ?? [];
  const pieces = items.reduce((sum, it) => sum + (Number(it.quantity) || 0), 0);
  const shortNo = shortInvoiceNumber(invoice.invoiceNo || '');
  const issuedDate = new Date(issuedAt);
  const isoDay = Number.isNaN(issuedDate.getTime()) ? '' : issuedDate.toISOString().slice(0, 10);
  const qrValue = `INV:${invoice.invoiceNo}|${isoDay}|${num(total)} ${currency}`;

  const stampLines: [string, string] =
    state === 'paid' ? [t('stamp.paid'), ''] :
    state === 'partial' ? [t('stamp.partial1'), t('stamp.partial2')] :
    state === 'refunded' ? [t('stamp.refunded'), ''] :
    [t('stamp.credit'), ''];
  const ringText = [shop.name, shop.address].filter(Boolean).join(' ✦ ') + ' ✦';

  const exchangeUntil = addDays(issuedAt, returnPolicyDays);

  return (
    <div ref={ref} className={`inv-sheet is-${bottom}`} dir={lang === 'ar' ? 'rtl' : 'ltr'} lang={lang}>
      <div className="inv-card">
        <div className="inv-main">
          <div className="inv-head">
            <div className="inv-brand">
              <div className="inv-logo">
                {shop.logoUrl ? <img src={shop.logoUrl} alt="" /> : logoInitial(shop.name)}
              </div>
              <div>
                <b>{shop.name}</b>
                {shop.address && <span>{shop.address}</span>}
              </div>
            </div>
            <div className="inv-ref">
              {t('invoice')}
              <b className="inv-n">{invoice.invoiceNo}</b>
            </div>
          </div>

          <h1 className="inv-hello">
            {firstName ? (
              <>
                {t('helloNamedPrefix')} <em>{firstName}</em>{t('helloNamedSuffix')}
              </>
            ) : (
              t('helloGeneric')
            )}
            <br />
            {t('helloLine2')}
          </h1>

          <div className="inv-line">
            <span>{t('date')}<b>{dateText}</b></span>
            {timeText && <span>{t('time')}<b><bdi>{timeText}</bdi></b></span>}
            {invoice.operator && <span>{t('cashier')}<b>{invoice.operator}</b></span>}
            <span>{t('payment.label')}<b>{methodText}</b></span>
          </div>

          <div className="inv-items">
            <div className="inv-row is-head">
              <div>{t('item')}</div>
              <div className="c">{t('qty')}</div>
              <div className="c">{t('price')}</div>
              <div className="e">{t('amount')}</div>
            </div>
            {items.map((it, i) => (
              <div className="inv-row" key={it.id || `${it.productId}-${i}`}>
                <div className="nm">{lang === 'ar' ? it.nameAr || it.nameEn : it.nameEn || it.nameAr}</div>
                <div className="c inv-n">{it.quantity}</div>
                <div className="c inv-n">{num(it.unitPrice)}</div>
                <div className="e inv-n">{num(it.total)}</div>
              </div>
            ))}
          </div>

          <div className="inv-low">
            <div>
              <div className="inv-big">
                <div>
                  <div className="lab">
                    {discount > 0 ? t('totalAfterDiscount', { amount: num(discount) }) : t('total')}
                  </div>
                  <div className="val">
                    <span className="inv-n">{num(total)}</span>
                    <small>{symbol}</small>
                  </div>
                </div>
                <svg className="inv-stamp" viewBox="0 0 200 200" aria-hidden="true">
                  <defs>
                    <path id={`inv-ring-${invoice.id}`} d="M100,100 m-74,0 a74,74 0 1,1 148,0 a74,74 0 1,1 -148,0" />
                  </defs>
                  <circle cx="100" cy="100" r="95" fill="none" stroke="currentColor" strokeWidth="4" />
                  <circle cx="100" cy="100" r="57" fill="none" stroke="currentColor" strokeWidth="2" />
                  <text fontSize="16" fill="currentColor" letterSpacing="1">
                    <textPath href={`#inv-ring-${invoice.id}`} startOffset="50%" textAnchor="middle">{ringText}</textPath>
                  </text>
                  {stampLines[1] ? (
                    <>
                      <text x="100" y="96" textAnchor="middle" fontSize="22" fill="currentColor">{stampLines[0]}</text>
                      <text x="100" y="122" textAnchor="middle" fontSize="22" fill="currentColor">{stampLines[1]}</text>
                    </>
                  ) : (
                    <text x="100" y="108" textAnchor="middle" fontSize="24" fill="currentColor">{stampLines[0]}</text>
                  )}
                </svg>
              </div>

              {state === 'partial' || state === 'unpaid' ? (
                <div className="inv-acct">
                  <div className="r"><span>{t('statement.thisInvoice')}</span><b className="inv-n">{num(total)}</b></div>
                  <div className="r"><span>{t('statement.paidToday')}</span><b className="inv-n">{paid > 0 ? `−${num(paid)}` : num(0)}</b></div>
                  <div className="now">
                    <span>{t('statement.remaining')}</span>
                    <b><span className="inv-n">{num(remaining)}</span> {symbol}</b>
                  </div>
                  {invoice.dueDate && (
                    <div className="due">{t('statement.dueDate', { date: formatLatinDate(invoice.dueDate, lang, { day: 'numeric', month: 'long', year: 'numeric' }) })}</div>
                  )}
                </div>
              ) : (
                <div className="inv-break">
                  {subtotal !== total && <span>{t('subtotal')} <span className="inv-n">{num(subtotal)}</span></span>}
                  {tax > 0 && <span>{t('includesTax')} <span className="inv-n">{num(tax)}</span></span>}
                  {pieces > 0 && <span>{t('pieces', { count: pieces })}</span>}
                  {state === 'paid' && <span>{t('paidAmount')} <span className="inv-n">{num(paid)}</span></span>}
                </div>
              )}
            </div>

            {state === 'partial' || state === 'unpaid' ? (
              <div className="inv-sign">
                {t('statement.signText')}
                <div className="ln">{t('statement.signLine')}</div>
              </div>
            ) : (
              <div className="inv-terms">
                {shop.phone && (
                  <>
                    {t('contact')} <bdi dir="ltr" className="inv-n">{shop.phone}</bdi>
                  </>
                )}
              </div>
            )}
          </div>
        </div>

        {bottom === 'warranty' && (
          <>
            <div className="inv-perf"><span>✂ {t('warranty.cut')}</span></div>
            <div className="inv-stub">
              {shortNo && <div className="inv-stub-giant">{shortNo}</div>}
              <div className="inv-stub-ring" />
              <div className="inv-stub-body">
                <h4>{t('warranty.title')}</h4>
                <div className="tx">
                  {t('warranty.text')}
                  {returnPolicyDays > 0 ? ` ${t('warranty.exchange', { days: returnPolicyDays })}` : ''}
                </div>
                <div className="grid">
                  {warrantySerials.slice(0, MAX_WARRANTY_SERIALS).map((s) => (
                    <div key={s.serialNumber}>
                      <span>{s.productName}</span>
                      <b className="inv-n">{s.serialNumber}</b>
                      {s.warrantyEndDate && (
                        <span>{t('warranty.until', { date: numericDate(s.warrantyEndDate, false) })}</span>
                      )}
                    </div>
                  ))}
                </div>
                {warrantySerials.length > MAX_WARRANTY_SERIALS && (
                  <div className="till">{t('warranty.more', { count: warrantySerials.length - MAX_WARRANTY_SERIALS })}</div>
                )}
                <div className="till">
                  {t('warranty.forInvoice', { no: invoice.invoiceNo })}
                  {!isWalkIn && ` ${t('warranty.forCustomer', { name: customerName })}`}
                </div>
              </div>
              <div>
                <div className="inv-qr"><QrCodeSvg value={qrValue} size={84} /></div>
                <span className="inv-qr-cap">{t('qrCaption')}</span>
              </div>
            </div>
          </>
        )}

        {bottom === 'exchange' && (
          <>
            <div className="inv-perf"><span>✂ {t('exchange.cut')}</span></div>
            <div className="inv-stub">
              {shortNo && <div className="inv-stub-giant">{shortNo}</div>}
              <div className="inv-stub-body">
                <h4>{t('exchange.title')}</h4>
                <div className="tx">{t('exchange.text', { days: returnPolicyDays })}</div>
                <div className="grid">
                  {exchangeUntil && (
                    <div><span>{t('exchange.validUntil')}</span><b className="inv-n">{numericDate(exchangeUntil, true)}</b></div>
                  )}
                  <div><span>{t('exchange.invoice')}</span><b className="inv-n">{invoice.invoiceNo}</b></div>
                  <div><span>{t('exchange.amount')}</span><b><span className="inv-n">{num(total)}</span> {symbol}</b></div>
                </div>
              </div>
              <div>
                <div className="inv-qr"><QrCodeSvg value={qrValue} size={84} /></div>
                <span className="inv-qr-cap">{t('qrCaption')}</span>
              </div>
            </div>
          </>
        )}

        {bottom === 'final' && (
          <div className="inv-stub is-mini">
            <div className="inv-stub-body">
              <h4>{t('final.title')}</h4>
              <div className="tx">{t('final.text')}</div>
            </div>
            <div className="inv-qr"><QrCodeSvg value={qrValue} size={54} /></div>
          </div>
        )}
      </div>
    </div>
  );
});

export default InvoiceSheet;
