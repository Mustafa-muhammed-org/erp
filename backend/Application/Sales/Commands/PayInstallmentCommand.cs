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

/// <param name="CashierShiftId">The shift the server has open for the collecting branch, or null when none is open.</param>
public sealed record PayInstallmentCommand(
    Guid ScheduleItemId,
    decimal PaidAmount,
    Guid? CashierShiftId,
    Guid BranchId,
    string PaymentMethod = "CASH",
    string? Notes = null
) : Inventory.Commands.IRequest<Result<InstallmentScheduleItem>>;

public sealed class PayInstallmentCommandHandler
    : Inventory.Commands.IRequestHandler<PayInstallmentCommand, Result<InstallmentScheduleItem>>
{
    private readonly AppDbContext _context;
    private readonly IPaymentAccountResolver _paymentAccountResolver;
    private readonly ILoyaltyService? _loyaltyService;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator? _sequenceGenerator;

    public PayInstallmentCommandHandler(
        AppDbContext context,
        IPaymentAccountResolver paymentAccountResolver,
        ILoyaltyService? loyaltyService = null,
        IAuditLogService? auditLogService = null,
        ITenantSequenceGenerator? sequenceGenerator = null)
    {
        _context = context;
        _paymentAccountResolver = paymentAccountResolver;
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

        // The method and the account of the collecting branch are checked before anything is written.
        // Only methods whose money lands in a treasury account can pay an installment.
        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return Result<InstallmentScheduleItem>.Failure("ERR_TENANT_REQUIRED", "AUTH");
        }

        string methodNorm;
        try
        {
            methodNorm = await _paymentAccountResolver.NormalizeAndAuthorizeAsync(cmd.PaymentMethod, tenantId.Value, allowCod: false, ct);
            if (!SalePaymentMethods.TreasuryMethods.Contains(methodNorm))
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_PAYMENT_METHOD_NOT_SUPPORTED", "PAYMENT");
            }
            await _paymentAccountResolver.EnsureConfiguredAsync(tenantId.Value, cmd.BranchId, methodNorm, ct);
        }
        catch (PaymentAccountException ex)
        {
            return Result<InstallmentScheduleItem>.Failure(ex.ErrorCode, "PAYMENT");
        }

        using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            // The shift stays open until this payment commits. If it was closed after it was looked up,
            // the payment is refused rather than written to a drawer that has already been counted.
            if (cmd.CashierShiftId.HasValue
                && !await _context.LockActiveShiftForShareAsync(tenantId.Value, cmd.CashierShiftId.Value, ct))
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_SHIFT_NOT_ACTIVE", "POS");
            }

            // Every payment on a contract takes the contract row lock first, so two payments on the same
            // contract (on the same installment or on different ones) are applied one after the other and
            // each one sees the remaining amount and the schedule the previous one left behind.
            var contractId = await _context.InstallmentScheduleItems
                .AsNoTracking()
                .Where(s => s.Id == cmd.ScheduleItemId)
                .Select(s => (Guid?)s.ContractId)
                .FirstOrDefaultAsync(ct);

            if (contractId == null)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_SCHEDULE_ITEM_NOT_FOUND", "INSTALLMENT", new[]
                {
                    new ErrorDetail("ScheduleItemId", "قسط الاستحقاق المطلوب غير موجود في النظام")
                });
            }

            var lockedContractIds = await _context.Database
                .SqlQuery<Guid>($@"SELECT id AS ""Value"" FROM installment_contracts WHERE id = {contractId.Value} FOR UPDATE")
                .ToListAsync(ct);

            // Read after the lock: the values are the ones committed by any payment that held it before.
            var contract = lockedContractIds.Count == 1
                ? await _context.InstallmentContracts
                    .Include(c => c.Schedules)
                    .FirstOrDefaultAsync(c => c.Id == contractId.Value, ct)
                : null;
            var item = contract?.Schedules.FirstOrDefault(s => s.Id == cmd.ScheduleItemId);

            if (contract == null || item == null)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_SCHEDULE_ITEM_NOT_FOUND", "INSTALLMENT", new[]
                {
                    new ErrorDetail("ScheduleItemId", "قسط الاستحقاق المطلوب غير موجود في النظام")
                });
            }

            if (contract.Status != InstallmentContractStatus.Active)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_CONTRACT_NOT_ACTIVE", "INSTALLMENT", new[]
                {
                    new ErrorDetail("Status", "عقد التقسيط غير نشط ولا يقبل التسديد")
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

            if (cmd.PaidAmount > contract.RemainingAmount)
            {
                return Result<InstallmentScheduleItem>.Failure("ERR_EXCEEDS_CONTRACT_REMAINING", "INSTALLMENT", new[]
                {
                    new ErrorDetail("PaidAmount", $"المبلغ المدفوع ({cmd.PaidAmount}) يتجاوز المتبقي على العقد ({contract.RemainingAmount})")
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
                item.Contract.RemainingAmount = Math.Round(item.Contract.RemainingAmount - cmd.PaidAmount, 4, MidpointRounding.AwayFromZero);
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
                    // The loyalty unlock above may already have loaded this customer, so the balance is
                    // read from the locked row rather than from the (possibly stale) tracked entity.
                    // The contract's tenant was checked when the contract was loaded.
                    var contractCustomerId = item.Contract.CustomerId;
                    lockedCustomer = await _context.Customers
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(c => c.Id == contractCustomerId, ct);
                    if (lockedCustomer == null)
                    {
                        return Result<InstallmentScheduleItem>.Failure("ERR_CUSTOMER_NOT_FOUND", "TREASURY", new[]
                        {
                            new ErrorDetail("CustomerId", "عميل عقد التقسيط غير موجود")
                        });
                    }
                    var lockedBalance = await _context.LockBalanceAsync(lockedCustomer, ct);
                    _context.WriteBalance(lockedCustomer, Math.Round(lockedBalance - cmd.PaidAmount, 4, MidpointRounding.AwayFromZero));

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

            // The money enters the account configured for this method in the collecting branch, locked FOR UPDATE.
            var activeCashBox = await _paymentAccountResolver.ResolveAndLockAsync(tenantId.Value, cmd.BranchId, methodNorm, ct);
            activeCashBox.CurrentBalance = Math.Round(activeCashBox.CurrentBalance + cmd.PaidAmount, 4, MidpointRounding.AwayFromZero);
            activeCashBox.UpdatedAt = DateTime.UtcNow;

            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                TenantId = item.Contract?.TenantId ?? tenantId,
                BranchId = cmd.BranchId,
                CashBoxId = activeCashBox.Id,
                CustomerId = lockedCustomer?.Id,
                TransactionType = "RECEIPT",
                Amount = cmd.PaidAmount,
                BalanceAfter = activeCashBox.CurrentBalance,
                ReferenceNumber = item.ReceiptVoucherNumber,
                PartyName = lockedCustomer?.Name ?? item.Contract?.CustomerName,
                VoucherDate = DateTimeOffset.UtcNow,
                Notes = $"تسديد قسط ({methodNorm}) — {item.ReceiptVoucherNumber}",
                // Only cash enters the drawer; this is what the shift's expected cash adds up.
                CashierShiftId = methodNorm == SalePaymentMethods.Cash ? cmd.CashierShiftId : null,
                CreatedBy = "InstallmentPayment",
                CreatedAt = DateTimeOffset.UtcNow
            });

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
        catch (PaymentAccountException ex)
        {
            await transaction.RollbackAsync(ct);
            return Result<InstallmentScheduleItem>.Failure(ex.ErrorCode, "PAYMENT");
        }
    }
}

