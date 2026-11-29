---
name: inventory-warehouse
description: Use for stock quantities, warehouses, shelves/racks/WMS layout, stock movements, receiving from purchases, dispatch orders and the dispatch queue, transfers between warehouses, stock counts and adjustments, reservations, serial numbers and warranty, barcodes, product import, and inventory cost/valuation. Describes where stock truth really lives, the known bugs, and the locking and movement rules.
---

# Inventory and warehouses

## Ground truth — where stock lives

- **Truth:** `warehouse_stock` (EF `WarehouseStock`): `tenant_id`, `warehouse_id`, `product_id`, `quantity` (**`int`**), `reserved_quantity` (`int`), optional `shelf_id`. `AvailableToPromise` is computed as `Math.Max(0, Quantity - ReservedQuantity)` — the clamp hides oversold stock.
- **Movement history:** two partial logs, `stock_movements` (EF `StockMovement`) and `inventory_transactions`. Neither is complete. Do not compute balances from them.
- **Warehouses and shelves:** `WarehousesController`, `WarehouseShelvesController` (`warehouse_shelves`, `22_warehouse_shelves.sql`), `WmsController`, dashboard `WarehousesRacksView.tsx`, `WarehouseLiveLayout.tsx`, `WmsRacksGrid.tsx`.
- **Stock operations:** `InventoryController` + `InventoryService` (adjustments, barcode lookup with a Redis cache key that is not tenant-scoped), `WarehouseDispatchController` + `DiscountEngineService.ApproveDispatchOrderAsync` (dispatch queue), `SerialTrackingController` + `SerialTrackingService`, `ProductImportService`.
- **Receiving:** `PurchaseBillsController` (one transaction: bill, stock increase, movement, FIFO layer, cash, supplier balance).
- **Cost:** `Product.CostPrice` is **overwritten with the last purchase price**. FIFO layers are written on purchase and **never consumed**. Sales snapshot `Product.CostPrice` as cost of goods.
- **Dashboard local-only screens:** products/stock add/edit, transfers (`TransfersView.tsx`), stock counts (`StockCountsView.tsx`), inbound/outbound (`InboundView.tsx`, `OutboundView.tsx`), delivery — data in `localStorage` via `storageService.ts`.

## Known bugs (`docs/SYSTEM_AUDIT_AND_ROADMAP.md`)

| Bug | Effect |
|---|---|
| B3 | Availability checked, then deducted, without row lock → overselling |
| B7 | `StockCountsView` calls a route that doesn't exist and swallows the failure → count "approved", quantities revert on reload |
| Dispatch approval | Two clicks deduct twice; `Math.Max(0, …)` hides the shortage |
| Return of an undispatched invoice | Inflates stock; reservations never released |
| Costing | Valuation jumps on every purchase (100 × 10 then 1 × 20 → 2,020 instead of 1,010) |
| Quantity type | `int` in EF, `NUMERIC` in some SQL → items sold by weight/length impossible |
| Barcode cache | Key without tenant id → one tenant can see another's product by barcode (when Redis is on) |
| Uniques | `warehouses.code` unique across the platform; registration inserts `WH-01` for each tenant → second tenant fails |

## Rules

1. **Stock changes only through a movement.** Every change to `warehouse_stock.quantity` writes a `stock_movements` row in the same transaction with: type, document reference (type + id), warehouse, product, quantity (positive) and direction, unit cost, user, timestamp. No direct quantity edits from screens; corrections are adjustment documents with a reason.
2. **Lock before you decide.** Inside the transaction, `SELECT … FROM warehouse_stock … FOR UPDATE` for every row you will change, in sorted `(warehouse_id, product_id)` order, then check availability, then update. Redis is optional and not a substitute.
3. **No clamping.** Never `Math.Max(0, …)` a quantity you are about to save. If the operation would make stock negative and negative stock is not allowed, reject with `ERR_INSUFFICIENT_STOCK` and the available quantity in `metadata`.
4. **Quantities in documents are > 0.** Direction comes from the document type.
5. **Transfers** are two movements (out of source, into destination) linked to one transfer document. If there is an in-transit state, stock in transit belongs to neither warehouse's available quantity.
6. **Counts** record counted vs. system quantity per line, then post one adjustment document for the differences, with approval when the value exceeds the user's limit. Posting is server-side and idempotent.
7. **Dispatch approval is idempotent.** Approving an already-approved order returns `ERR_ALREADY_APPROVED` (409) and changes nothing.
8. **Serials:** a product flagged as serial-tracked cannot be received, sold, returned or transferred without its serial numbers; a serial is unique per tenant and has one current location/owner.
9. **Cache keys include the tenant id.** `erp:{tenantId}:barcode:{code}`, and are invalidated when the product changes.
10. **Costing is a business decision.** Do not switch between last-price, FIFO and weighted average on your own. If a task needs a costing change, stop and ask; then implement it end to end (receipt, sale, return, adjustment, valuation report).
11. **Warehouse codes and shelf codes** are unique per tenant, not globally.

## Procedure

1. Identify whether the screen uses the server (`fetch('/api/…')`) or `storageService.ts`. If local-only, moving it to the server is a planned task with its own plan.
2. Read the server path end to end, including who else writes `warehouse_stock` for the same product (sales, purchases, returns, dispatch, transfers, adjustments).
3. Plan and confirm (stock is a confirmation-required area).
4. Implement with rules 1–11 and `backend-dotnet` transaction/lock patterns.
5. Verify: quantity before/after in `warehouse_stock`, the `stock_movements` row, two parallel requests for the last unit (exactly one succeeds), repeated approval (second is rejected), other tenant (404), negative/zero quantity (400).
