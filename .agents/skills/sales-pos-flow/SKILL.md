---
name: sales-pos-flow
description: Use for sales invoices, POS checkout, cart pricing, discounts and manager overrides, payment methods (cash, card, credit, installments, Zain Cash, Qi Card), customer credit limits, sales returns, quotations, installment contracts and payments, cashier shifts and Z-reports, invoice numbering and receipts — in backend, dashboard or Flutter. Describes the real checkout path, the open bugs B1–B8, and the rules every sale must satisfy.
---

# Sales, POS and returns

## Ground truth — the real paths

**Server checkout** — `DiscountEngineService.CreatePosInvoiceAsync` (`backend/Services/DiscountEngineService.cs`, ~1,500 lines). Called by:
- `POST /api/pos/checkout` and `POST /api/pos/invoices` — `PosTerminalController`
- `POST /api/invoices` (also `/api/v1/invoices`, `/api/sales`) — `InvoicesController`

What it does today: optional Redis lock (skipped silently without Redis) → one EF transaction → recomputes prices on the server → deducts `warehouse_stock.quantity` and writes a `StockMovement` → cost of goods = snapshot of `Product.CostPrice` → tax fixed at 5% (`* 0.05m`) → routes payment: cash/card to treasury, credit to `customers.current_balance`, installments to a contract and schedule → loyalty points → serial numbers.

**Other paths**
- Manager override: `ValidateDiscountAsync`, `AuthorizeManagerOverrideAsync` (fixed PINs — security finding).
- Shifts: `POST /api/pos/shifts/open`, `GET /api/pos/shifts/{id}/summary`, `POST /api/pos/shifts/close`.
- Returns: `GET /api/invoices/{id}/returnable-items`, `POST /api/invoices/{id}/returns` → `SalesReturnService`.
- Quotations: `QuotationService` (convert to invoice).
- Installments: `InstallmentsController` + `Application/Sales/Commands/*InstallmentCommand.cs`.

**Dashboard** — `PosTerminalView.tsx`, `CreateInvoiceView.tsx`, `SalesInvoicesView.tsx`, `ShiftsView.tsx`, `InstallmentsView.tsx`, `QuotationsView.tsx`, `ReturnsWarrantyView.tsx`. Most of these are **local-first**: the sale is written to `localStorage` through `storageService.ts`, the receipt prints, stock is decremented locally, and the server call (if any) fails silently — local ids like `PRD-1234` are not `Guid`s.

**Flutter** — `mobile-app/lib/screens/desktop_pos_screen.dart`, `pos_checkout_view.dart`; calls `/api/v1/pos/checkout` which does not exist on the server (server route is `/api/pos/checkout`).

## Open bugs you must not build on (`docs/SYSTEM_AUDIT_AND_ROADMAP.md`)

| ID | Bug |
|---|---|
| B1 | Invoice-level discount has no cap and no permission: discount = total → invoice 0, marked paid, stock leaves |
| B2 | Zero/negative quantities accepted |
| B3 | Stock checked then deducted without a row lock: two cashiers sell the last unit |
| B4 | Sales return has no financial effect (cash stays in the till, revenue stays) |
| B5 | Nothing reduces `Customer.CurrentBalance` when installments are paid |
| B6 | Shift close adds cash to the treasury a second time; repeatable |
| B8 | Dashboard prints and deducts stock locally before the server call, which fails |
| §2.4 | Credit and installment sales stay `UNPAID` forever; profit counts only `PAID` → revenue 0 |
| §2.5 | Random 4-digit invoice numbers (collisions); no idempotency (retry = second invoice); `CreditLimit == 0` treated as unlimited and typed customer names create duplicates; Zain Cash / Qi Card marked paid with no treasury entry; quotation → invoice skips stock, treasury and cost; product requiring serial sold without serial; user approves own return |

## Rules every sale must satisfy

1. **Server is authoritative.** The client sends product ids, quantities, chosen price list, requested discount and payments. The server loads prices, computes line totals, discounts, tax and the grand total. Client totals are ignored (or compared and rejected with `ERR_TOTAL_MISMATCH`).
2. **Quantities > 0.** Reject zero and negative with `ERR_INVALID_QUANTITY`. Returns are separate documents that reference the original invoice line.
3. **Discounts are bounded.** Line and invoice discounts are ≥ 0 and ≤ the line/invoice amount. Above the cashier's limit (`MaxCashierDiscountPercent`) requires a server-verified manager approval token, consumed once. Every override is audited.
4. **Stock is locked.** Inside the transaction, lock each `warehouse_stock` row (`SELECT … FOR UPDATE`, ids sorted) before checking availability. Never rely on the Redis lock alone.
5. **One transaction** writes: invoice, lines, stock movements, stock balance, payment/treasury entries, customer balance, loyalty, serials. Any failure rolls back everything.
6. **Idempotent create.** New or changed create-sale endpoints accept an `Idempotency-Key` header, store `(tenant_id, key) → invoice id + response`, and return the original response on retry. The client generates one key per sale attempt and reuses it on retry.
7. **Numbering** comes from a per-tenant counter under lock, never `Random`.
8. **Payments add up.** Sum of payments = invoice total (cash change handled explicitly). Each payment method has an explicit treasury account; electronic wallets (Zain Cash, Qi Card) create a treasury entry in their own account, not "paid" with nothing behind it.
9. **Credit sales** check the customer's limit under a lock on the customer row. The meaning of `CreditLimit = 0` ("no credit" vs "unlimited") is a business rule: **ask before changing it.** Never create a customer implicitly from a typed name.
10. **Currency** is explicit on the invoice with the exchange rate used. Never infer currency from amount size; never apply a fixed rate like 1520 in code.
11. **Receipt after success.** Print only after the server confirmed the sale (or, for a designed offline mode, after the sale is durably queued with its idempotency key — offline mode is a separate approved feature, not a fallback).

## Returns, shifts, installments — rules for fixes

These need business decisions. Before implementing, write the intended effect and get confirmation:
- **Return:** quantity ≤ sold − already returned; stock back to the original warehouse at the original cost; refund method (cash out of which box, or reduce customer balance — never both); approval by a different user than the requester when above a threshold.
- **Shift close:** cash sales were already posted to the treasury at sale time; closing records counted cash, expected cash and the difference — it must not add sales again. Closing twice must be rejected (`ERR_SHIFT_ALREADY_CLOSED`).
- **Installment payment:** lock the contract and customer, apply to the oldest due schedule item, reduce the customer balance, post to the treasury account of the payment method, mark the invoice paid when fully settled.

## Procedure for a change in this area

1. Read the relevant part of `CreatePosInvoiceAsync` (or the return/shift/installment service) in full.
2. Check whether the dashboard screen you care about uses this server path or `storageService.ts`. If it is local-only, wiring it to the server is a larger task — say so before starting.
3. Plan and confirm (sales is a confirmation-required area).
4. Implement following the rules above and `backend-dotnet`.
5. Verify with curl and SQL: invoice row, lines, `warehouse_stock`, `stock_movements`, cash box / treasury transaction, customer balance. Then failure paths: negative qty, excessive discount, insufficient stock, two parallel sales of the last unit, same `Idempotency-Key` twice, other tenant.
