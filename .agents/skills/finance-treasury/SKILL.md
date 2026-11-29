---
name: finance-treasury
description: Use for cash boxes and treasury accounts, receipt and payment vouchers, expenses and recurring expenses, supplier payments and balances, customer receivables and balances, purchase bills and purchase returns money effects, partners and profit distribution, currency and exchange rates, profit/KPI calculations and financial reports. Describes how money really moves today (stored balances, partial ledger), the known financial bugs, and the rules for any change that moves money.
---

# Finance and treasury

## Ground truth — how money is tracked

There is **no double-entry ledger**. Money is tracked as **stored balances** plus a partial log:

- Balances: `cash_boxes.current_balance` (EF `CashBox`), `customers.current_balance`, `suppliers.current_balance`.
- Log: `treasury_transactions` — written by **some** paths only.
- Controllers/services: `TreasuryController` (accounts, vouchers, transfers), `FinanceController` (`/api/finance/kpis`), `ExpensesController` + `ExpenseService`, `RecurringExpensesController` + `RecurringExpenseService`, `SuppliersController`, `PurchaseBillsController`, `PurchaseReturnsController` + `PurchaseReturnService`, `PartnersController` + `PartnersService`, `CustomersController`, `DashboardController`.
- Profit is computed on the fly: `PAID` invoices − cost of goods − expenses. Nothing is closed or locked per period.
- Dashboard: `FinanceTreasuryView.tsx`, `ExpensesView.tsx`, `PartnersView.tsx`, `ReportsView.tsx` — hybrid or local. `storageService.ts` contains its own treasury logic, including currency guessing by amount size and a "self-healing" balance reset.

## Known financial bugs (`docs/SYSTEM_AUDIT_AND_ROADMAP.md` §2.4–2.5)

- Credit and installment sales never become revenue (stay `UNPAID`; profit filters `PAID`).
- Lost updates on every balance: read, add in C#, write back, no lock.
- Balance changes without a log row: quick expense, partner transactions, installment payment, contract down payment, purchase-return refund. Many pick "the first active cash box" with no ordering.
- Multi-currency is cosmetic: no exchange-rate table, IQD↔USD treated 1:1 in places, account currency editable while it has a balance.
- Treasury can go negative without a check.
- Partners: nothing stored; profit shares recomputed with today's percentages (changing a percentage rewrites history); withdrawals unlimited.
- Two different profit formulas (`/api/finance/kpis` uses current cost; partners use cost at sale time); revenue includes tax; `RealizedProfit = Max(0, …)` hides losses.
- Purchase bill cancel ignores later payments/returns; cash purchase return counted twice (supplier balance reduced **and** cash increased); purchase totals trusted from the client.
- Recurring expense confirmed twice pays twice. Monthly budget cap is display-only.
- Manual vouchers cannot be cancelled or reversed; their dates come from the client with no period lock.
- Dashboard: currency guessed from amount (`amount > 10000`) at a fixed 1520 rate; cash rounded to 250 in any currency.

## Rules for any change that moves money

1. **Every balance change has a log row in the same transaction.** Changing `cash_boxes.current_balance`, `customers.current_balance` or `suppliers.current_balance` without a matching `treasury_transactions` (or customer/supplier ledger) row is forbidden. The row records: account, amount, direction, currency, exchange rate, source document type + id, user, timestamp.
2. **Atomic balance updates.** `UPDATE cash_boxes SET current_balance = current_balance + {delta} WHERE id = {id} AND tenant_id = {tenant}` or lock the row with `FOR UPDATE` first. Never read-modify-write in C#.
3. **Explicit accounts.** The user or the configuration chooses the cash box / bank / wallet account. Never "first active box".
4. **No negative cash** unless the account is explicitly allowed to go negative; reject with `ERR_INSUFFICIENT_FUNDS`.
5. **One effect per event.** A purchase return reduces the supplier balance **or** refunds cash, never both. A shift close does not re-add sales. Confirming a recurring expense twice is rejected.
6. **Corrections are reversals.** Vouchers and posted documents are never edited or deleted; cancellation creates a reversing entry linked to the original, and is blocked if later documents depend on it (payments against a bill, returns against an invoice).
7. **Currency is explicit.** Store amount, currency and the exchange rate used. Converting requires a rate from a rate table with a date; never 1:1, never a constant in code, never guessed from the size of the number. An account's currency cannot change while it has a balance or history.
8. **Money is `decimal`/`NUMERIC`.** Rounding to the currency's scale only at the end. IQD has no practical fractional unit; do not round USD to 250.
9. **Profit is one formula** documented in one place. Revenue excludes tax. Losses are shown as negative, never clamped to zero. When credit and installment sales count as revenue (at invoice, or as cash is collected) is the owner's decision. Ask; do not pick one.
10. **Dates and periods** use the tenant time zone. A back-dated voucher needs permission; future dates are rejected.

## Decisions that are not yours

Ask before implementing anything that depends on: revenue recognition (cash vs. accrual), how partners' profit is computed and frozen, rounding rules, which accounts exist by default, tax rate and whether prices include tax, or introducing a double-entry ledger (planned in the audit roadmap Phase 4, not a drive-by).

## Procedure

1. Trace every place that writes the balances involved (`grep -rn "CurrentBalance" backend`), not just the one in your task.
2. Plan the exact rows that will be written for success and for reversal. Confirm.
3. Implement with `backend-dotnet` transaction and lock patterns.
4. Verify in SQL: balance before/after equals the sum of new log rows; two parallel payments on one balance both apply; reversal returns the balance exactly; other tenant cannot see or post.
