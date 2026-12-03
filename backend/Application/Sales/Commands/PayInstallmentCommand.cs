using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Erp.Domain.Common;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;
using ERP.Warehouse.Api.Services;

namespace Erp.Application.Sales.Commands;

public sealed record PayInstallmentCommand(
    Guid ScheduleItemId,
    decimal PaidAmount,
    Guid? CashierShiftId,
    string PaymentMethod = "CASH",
    string? Notes = null
) : Inventory.Commands.IRequest<Result<InstallmentScheduleItem>>;

public sealed class PayInstallmentCommandHandler
    : Inventory.Commands.IRequestHandler<PayInstallmentCommand, Result<InstallmentScheduleItem>>
{
    private readonly AppDbContext _context;
    private readonly ILoyaltyService? _loyaltyService;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator? _sequenceGenerator;

    public PayInstallmentCommandHandler(
        AppDbContext context,
        ILoyaltyService? loyaltyService = null,
        IAuditLogService? auditLogService = null,
        ITenantSequenceGenerator? sequenceGenerator = null)
    {
        _context = context;
        _loyaltyService = loyaltyService;
        _auditLogService = auditLogService;
        _sequenceGenerator = sequenceGenerator;
    }

    public async Task<Result<InstallmentScheduleItem>> Handle(PayInstallmentCommand cmd, CancellationToken ct)
    {
        if (cmd.PaidAmount <= 0)
        {
            return Result<InstallmentScheduleItem>.Failure("ERR_INVALID_PAYMENT_AMOUNT", "INSTALLMENT", new[]
            {
                new ErrorDetail("PaidAmount", "مبلغ السداد يجب أن يكون أكبر من الصفر")
            });
        }

        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var item = await _context.InstallmentScheduleItems
                .FromSqlInterpolated($@"SELECT * FROM installment_schedule_items WHERE id = {cmd.ScheduleItemId} FOR UPDATE")
                .Include(s => s.Contract)
                .ThenInclude(c => c!.Schedules)
                .FirstOrDefaultAsync(ct);

            if (item == null)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_SCHEDULE_ITEM_NOT_FOUND", "INSTALLMENT", new[]
                {
                    new ErrorDetail("ScheduleItemId", "قسط الاستحقاق المطلوب غير موجود في النظام")
                });
            }

            if (item.Status == InstallmentScheduleStatus.Paid)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_ALREADY_PAID", "INSTALLMENT", new[]
                {
                    new ErrorDetail("Status", "هذا القسط مسدد بالفعل بالكامل مسبقاً")
                });
            }

            var outstandingOnItem = item.Amount - item.PaidAmount;
            if (cmd.PaidAmount > outstandingOnItem)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_EXCEEDS_REMAINING_ON_ITEM", "INSTALLMENT", new[]
                {
                    new ErrorDetail("PaidAmount", $"المبلغ المدفوع ({cmd.PaidAmount}) يتجاوز المتبقي على هذا القسط ({outstandingOnItem})")
                });
            }

            var previousContractRemaining = item.Contract?.RemainingAmount;
            item.PaidAmount += cmd.PaidAmount;
            item.CashierShiftId = cmd.CashierShiftId;
            item.PaymentMethod = cmd.PaymentMethod;
            item.Notes = cmd.Notes;
            var receiptTenantId = item.Contract?.TenantId ?? _context.CurrentTenantId;
            item.ReceiptVoucherNumber = _sequenceGenerator != null && receiptTenantId.HasValue && receiptTenantId.Value != Guid.Empty
                ? await _sequenceGenerator.NextCodeAsync(receiptTenantId.Value, SequenceEntityType.ReceiptVoucher, ct)
                : $"REC-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

            if (item.PaidAmount >= item.Amount)
            {
                item.Status = InstallmentScheduleStatus.Paid;
                item.PaidDate = DateTime.UtcNow;
            }
            else
            {
                item.Status = InstallmentScheduleStatus.PartiallyPaid;
            }

            Customer? lockedCustomer = null;
            if (item.Contract != null)
            {
                item.Contract.RemainingAmount = Math.Max(0, item.Contract.RemainingAmount - cmd.PaidAmount);
                item.Contract.UpdatedAt = DateTime.UtcNow;

                bool allPaid = item.Contract.Schedules.All(s => s.Status == InstallmentScheduleStatus.Paid);
                if (allPaid)
                {
                    item.Contract.Status = InstallmentContractStatus.Completed;
                    if (item.Contract.InvoiceId != Guid.Empty)
                    {
                        var linkedInvoice = await _context.SalesInvoices
                            .FirstOrDefaultAsync(i => i.Id == item.Contract.InvoiceId, ct);
                        if (linkedInvoice != null)
                        {
                            linkedInvoice.PaymentStatus = "PAID";
                        }
                        if (_loyaltyService != null)
                        {
                            await _loyaltyService.UnlockFrozenPointsForInvoiceAsync(item.Contract.InvoiceId, item.Contract.Id, "InstallmentPayoff", ct);
                        }
                    }
                }

                if (item.Contract.CustomerId != Guid.Empty)
                {
                    lockedCustomer = await _context.Customers
                        .FromSqlInterpolated($@"SELECT * FROM customers WHERE id = {item.Contract.CustomerId} FOR UPDATE")
                        .FirstOrDefaultAsync(ct);
                    if (lockedCustomer != null)
                    {
                        lockedCustomer.CurrentBalance = Math.Round(lockedCustomer.CurrentBalance - cmd.PaidAmount, 4, MidpointRounding.AwayFromZero);
                        lockedCustomer.UpdatedAt = DateTime.UtcNow;

                        _context.CustomerLedgers.Add(new CustomerLedger
                        {
                            TenantId = item.Contract.TenantId ?? _context.CurrentTenantId,
                            CustomerId = lockedCustomer.Id,
                            TransactionType = CustomerLedgerTransactionTypes.ReceiptVoucher,
                            ReferenceId = item.Id,
                            ReferenceNumber = item.ReceiptVoucherNumber,
                            Debit = 0m,
                            Credit = cmd.PaidAmount,
                            RunningBalance = lockedCustomer.CurrentBalance,
                            Notes = $"تسديد قسط #{item.InstallmentNumber} — {item.ReceiptVoucherNumber}",
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }
            }

            // Register Cash/Card/Wallet Flow into Active Treasury Account with FOR UPDATE lock + TreasuryTransaction
            var methodNorm = (cmd.PaymentMethod ?? "CASH").Trim().ToUpperInvariant();
            if (methodNorm is "CASH" or "CARD" or "CREDIT_CARD" or "ZAIN_CASH" or "QI_CARD" or "ZAINCASH" or "QICARD" or "WALLET")
            {
                var preferredType = methodNorm == "CASH" ? "Cashbox" : (methodNorm is "CARD" or "CREDIT_CARD" ? "BankAccount" : "DigitalWallet");
                var boxId = await _context.CashBoxes
                    .Where(cb => cb.IsActive)
                    .OrderByDescending(cb => cb.AccountType == preferredType)
                    .ThenByDescending(cb => cb.IsDefaultPos)
                    .ThenBy(cb => cb.Code)
                    .Select(cb => (Guid?)cb.Id)
                    .FirstOrDefaultAsync(ct);

                if (boxId.HasValue)
                {
                    var activeCashBox = await _context.CashBoxes
                        .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {boxId.Value} FOR UPDATE")
                        .FirstOrDefaultAsync(ct);

                    if (activeCashBox != null)
                    {
                        activeCashBox.CurrentBalance = Math.Round(activeCashBox.CurrentBalance + cmd.PaidAmount, 4, MidpointRounding.AwayFromZero);
                        activeCashBox.UpdatedAt = DateTime.UtcNow;

                        _context.TreasuryTransactions.Add(new TreasuryTransaction
                        {
                            TenantId = item.Contract?.TenantId ?? _context.CurrentTenantId,
                            CashBoxId = activeCashBox.Id,
                            CustomerId = lockedCustomer?.Id,
                            TransactionType = "RECEIPT",
                            Amount = cmd.PaidAmount,
                            BalanceAfter = activeCashBox.CurrentBalance,
                            ReferenceNumber = item.ReceiptVoucherNumber,
                            PartyName = lockedCustomer?.Name ?? item.Contract?.CustomerName,
                            VoucherDate = DateTimeOffset.UtcNow,
                            Notes = $"تسديد قسط ({methodNorm}) — {item.ReceiptVoucherNumber}",
                            CreatedBy = "InstallmentPayment",
                            CreatedAt = DateTimeOffset.UtcNow
                        });
                    }
                }
            }

            _auditLogService?.QueueLog(
                action: "INSTALLMENT_PAYMENT",
                entityName: "installment_contracts",
                entityId: (item.Contract?.Id ?? item.ContractId).ToString(),
                oldValues: previousContractRemaining.HasValue ? new { remainingAmount = previousContractRemaining.Value } : null,
                newValues: new
                {
                    contractNumber = item.Contract?.ContractNumber,
                    invoiceNumber = item.Contract?.InvoiceNumber,
                    customerName = lockedCustomer?.Name ?? item.Contract?.CustomerName,
                    installmentNumber = item.InstallmentNumber,
                    paidAmount = cmd.PaidAmount,
                    remainingAmount = item.Contract?.RemainingAmount ?? 0m,
                    paymentMethod = methodNorm,
                    voucherNumber = item.ReceiptVoucherNumber,
                    status = item.Contract?.Status.ToString() ?? item.Status.ToString(),
                    notes = cmd.Notes
                },
                tenantIdOverride: item.Contract?.TenantId ?? _context.CurrentTenantId);

            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return Result<InstallmentScheduleItem>.Success(item);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(ct);
            return Result<InstallmentScheduleItem>.Failure("ERR_PAY_INSTALLMENT_FAILED", "INSTALLMENT", new[]
            {
                new ErrorDetail("Execution", ex.Message)
            });
        }
    }
}

