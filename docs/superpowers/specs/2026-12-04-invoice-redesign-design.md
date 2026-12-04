# Sales invoice redesign (A4)

Status: approved by the owner in the browser mockups on 2026-12-04, then built.

## Intent

The A4 sales invoice looked dated and generic. It also showed fake data: a Saudi ZATCA QR code, a hardcoded customer tax number, and a discount silently clamped to the subtotal. The new invoice should feel distinctive and modern, carry the identity shared with Inbex (Thmanyah Sans, Electric Indigo `#6000FF`), and be honest. It shows only data the system really has.

## The design (as approved)

- **Header:** shop logo or initial and name on one side, invoice number on the other.
- **Greeting:** the customer's first name in brand indigo, in a large headline: "شكراً أحمد، هذي مشترياتك اليوم." Walk-in customers get a generic thank-you instead.
- **Facts line:** one quiet line with muted labels and bold values: date, time, cashier, payment. It has no background box (the owner rejected the purple box).
- **Items table:** hairline rows with item, quantity, unit price and amount.
- **Total:** a large open total with the discount noted above it, and a round stamp next to it showing the payment state: paid, partially paid, or on credit.
- **Unpaid or partially paid:** a small account statement under the total showing this invoice, paid today, and the remaining amount on this invoice. A customer signature line sits on the other side.
- **Bottom block:** always purple, so every invoice ends the same way. It picks one of three forms:
  1. **Warranty stub.** Used when any sold unit has a warranty serial. It sits under a perforated "cut here" line, with the big invoice number outlined and the serial numbers with their warranty end dates.
  2. **Exchange stub.** Used when there is no warranty and the shop's return period is more than 0 days. It is perforated and shows "valid until" (invoice date plus return days), the invoice number and the amount.
  3. **Final-sale strip.** Used otherwise. It is short, not perforated, and shows the final-sale notice and a QR code.

## Decisions made while building (owner to review)

- **Previous balance and "now due" are not shown.** The mockup had "رصيدك السابق" and "المستحق عليك الآن". The system does not store the customer's balance at the time of an invoice; only the current balance exists. Printing the current balance on a reprinted old invoice would be wrong. Audit finding B5 (installment payments never reduce the balance) also makes the current balance unreliable. The statement therefore covers this invoice only. Adding a balance snapshot at sale time is a separate change to the money flow and needs the owner's confirmation.
- **Return period is a new shop setting:** `returnPolicyDays`, from 0 to 365, stored server-side in the company features (`/api/company/settings`) next to the prep-slip settings. Default 0 means final sale. It is edited in Settings next to the receipt footer.
- **The paid amount comes from the invoice status, not from a column.** The `sales_invoices.paid_amount` column exists in SQL, but the EF model does not map it and no code writes it, so it is always 0 and cannot be trusted. The sheet therefore treats `paid` as fully paid and `credit` or `pending` as unpaid (paid 0). The partially-paid state (its stamp and statement) is built and is driven by an optional `paidAmount`, but nothing provides one yet. It will show once the sale flow records real paid amounts, which is a separate change to the money flow.
- **Warranty serials come from the serial tracking API:** `GET /api/serial-tracking?query=<invoice number>`, filtered to an exact invoice-number match. If that request fails, the modal shows a visible notice that warranty data could not be loaded. The printed invoice then falls back to the exchange or final-sale form, rather than inventing serials.
- **The QR code encodes the invoice reference** (shop, invoice number, date, total), using the existing `QrCodeSvg` generator. There is no public verification page yet, so the label reads "رمز الفاتورة" and does not promise verification.
- **Printing** uses the same React markup, serialised into a print iframe together with the sheet CSS and the bundled font files. Screen and paper are therefore identical.

## Non-goals

- The thermal 80/58 mm POS receipt (separate design later).
- A public invoice or warranty verification page.
- A WhatsApp PDF attachment. The existing WhatsApp text share stays.

## Files

- `web-dashboard/src/components/invoices/InvoiceSheet.tsx`, `invoiceSheet.css`: the new sheet.
- `web-dashboard/src/components/modals/InvoiceDetailsModal.tsx`: uses the sheet, prints it, loads serials, and has its hooks fixed so none follow the early return.
- `backend/Models/TenantFeatures.cs` and `backend/Services/TenantFeatureService.cs` (`ReturnPolicyDays`).
- `web-dashboard/src/context/settings-context.tsx`, `components/views/SettingsView.tsx`, `types/warehouse.ts`, `App.tsx` (mapping), and `locales/{ar,en}.json`.
