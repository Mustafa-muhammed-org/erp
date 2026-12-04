using Microsoft.EntityFrameworkCore;
using ERP.Warehouse.Api.Data;
using ERP.Warehouse.Api.Models;

namespace ERP.Warehouse.Api.Services;

public interface IExpenseService
{
    Task<List<ExpenseCategoryDto>> GetCategoriesAsync();
    Task<ApiResponse<ExpenseCategoryDto>> CreateCategoryAsync(CreateExpenseCategoryRequest request);
    Task<ApiResponse<ExpenseCategoryDto>> UpdateCategoryAsync(Guid id, UpdateExpenseCategoryRequest request);
    Task<ApiResponse<bool>> DeleteCategoryAsync(Guid id);

    Task<List<ExpenseVoucherDto>> GetVouchersAsync(DateTime? fromDate, DateTime? toDate, Guid? categoryId, string? status);
    Task<ExpenseVoucherDto?> GetVoucherByIdAsync(Guid id);
    Task<ApiResponse<ExpenseVoucherDto>> CreateVoucherAsync(CreateExpenseVoucherRequest request, string? createdBy);
    Task<ApiResponse<ExpenseVoucherDto>> UpdateVoucherAsync(Guid id, UpdateExpenseVoucherRequest request, string? updatedBy);
    Task<ApiResponse<ExpenseVoucherDto>> ApproveVoucherAsync(Guid id, ApproveExpenseVoucherRequest request, string? approvedBy);
    Task<ApiResponse<ExpenseVoucherDto>> RejectVoucherAsync(Guid id, string? rejectedBy, string? reason);
    Task<ApiResponse<ExpenseVoucherDto>> VoidVoucherAsync(Guid id, string? voidedBy, string? reason);
    Task<ExpensesSummaryDto> GetSummaryAsync(DateTime? startDate, DateTime? endDate);
}

public class ExpenseService : IExpenseService
{
    private readonly AppDbContext _context;
    private readonly ILogger<ExpenseService> _logger;
    private readonly IAuditLogService? _auditLogService;
    private readonly ITenantSequenceGenerator _sequenceGenerator;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IBranchContextService? _branchContext;

    public ExpenseService(
        AppDbContext context,
        ILogger<ExpenseService> logger,
        ITenantSequenceGenerator sequenceGenerator,
        IAuditLogService? auditLogService = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IBranchContextService? branchContext = null)
    {
        _context = context;
        _logger = logger;
        _sequenceGenerator = sequenceGenerator;
        _auditLogService = auditLogService;
        _realtimePublisher = realtimePublisher;
        _branchContext = branchContext;
    }

    public async Task<List<ExpenseCategoryDto>> GetCategoriesAsync()
    {
        return await _context.ExpenseCategories
            .AsNoTracking()
            .OrderBy(c => c.Code)
            .ThenBy(c => c.Name)
            .Select(c => new ExpenseCategoryDto(
                c.Id,
                c.Code,
                c.Name,
                c.MonthlyBudgetCap,
                c.Description,
                c.IsActive,
                c.CreatedAt,
                c.UpdatedAt
            ))
            .ToListAsync();
    }

    public async Task<ApiResponse<ExpenseCategoryDto>> CreateCategoryAsync(CreateExpenseCategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "EXPENSES");
        }

        var budgetCap = request.MonthlyBudgetCap ?? 0.0000m;
        if (budgetCap < 0)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_INVALID_CATEGORY_BUDGET", "EXPENSES");
        }

        var existingCodes = await _context.ExpenseCategories
            .AsNoTracking()
            .Select(c => c.Code)
            .ToListAsync();

        var maxSeq = 0;
        foreach (var existingCode in existingCodes)
        {
            if (existingCode != null && existingCode.StartsWith("CAT-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(existingCode.AsSpan(4), out var parsedSeq) && parsedSeq > maxSeq)
            {
                maxSeq = parsedSeq;
            }
        }

        var nextSeq = Math.Max(existingCodes.Count + 1, maxSeq + 1);
        var generatedCode = $"CAT-{nextSeq:D3}";
        while (existingCodes.Any(c => string.Equals(c, generatedCode, StringComparison.OrdinalIgnoreCase)))
        {
            nextSeq++;
            generatedCode = $"CAT-{nextSeq:D3}";
        }

        var category = new ExpenseCategory
        {
            Code = generatedCode,
            Name = request.Name.Trim(),
            MonthlyBudgetCap = Math.Round(budgetCap, 4, MidpointRounding.AwayFromZero),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.ExpenseCategories.Add(category);
        await _context.SaveChangesAsync();

        var dto = new ExpenseCategoryDto(
            category.Id,
            category.Code,
            category.Name,
            category.MonthlyBudgetCap,
            category.Description,
            category.IsActive,
            category.CreatedAt,
            category.UpdatedAt
        );

        return ApiResponse<ExpenseCategoryDto>.Ok(dto);
    }

    public async Task<ApiResponse<ExpenseCategoryDto>> UpdateCategoryAsync(Guid id, UpdateExpenseCategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NAME_REQUIRED", "EXPENSES");
        }

        var category = await _context.ExpenseCategories.FindAsync(id);
        if (category == null)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_CATEGORY_NOT_FOUND", "EXPENSES");
        }

        var budgetCap = request.MonthlyBudgetCap ?? category.MonthlyBudgetCap;
        if (budgetCap < 0)
        {
            return ApiResponse<ExpenseCategoryDto>.Fail("ERR_INVALID_CATEGORY_BUDGET", "EXPENSES");
        }

        category.Name = request.Name.Trim();
        category.MonthlyBudgetCap = Math.Round(budgetCap, 4, MidpointRounding.AwayFromZero);
        category.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        category.IsActive = request.IsActive;
        category.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var dto = new ExpenseCategoryDto(
            category.Id,
            category.Code,
            category.Name,
            category.MonthlyBudgetCap,
            category.Description,
            category.IsActive,
            category.CreatedAt,
            category.UpdatedAt
        );

        return ApiResponse<ExpenseCategoryDto>.Ok(dto);
    }

    public async Task<ApiResponse<bool>> DeleteCategoryAsync(Guid id)
    {
        var category = await _context.ExpenseCategories.FindAsync(id);
        if (category == null)
        {
            return ApiResponse<bool>.Fail("ERR_CATEGORY_NOT_FOUND", "EXPENSES");
        }

        var hasVouchers = await _context.ExpenseVouchers.AnyAsync(v => v.ExpenseCategoryId == id);
        if (hasVouchers)
        {
            category.IsActive = false;
            category.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ApiResponse<bool>.Ok(true, new Dictionary<string, object> { ["deactivated"] = true });
        }

        _context.ExpenseCategories.Remove(category);
        await _context.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true);
    }

    public async Task<List<ExpenseVoucherDto>> GetVouchersAsync(DateTime? fromDate, DateTime? toDate, Guid? categoryId, string? status)
    {
        var query = _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .AsNoTracking()
            .AsQueryable();

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: false);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return new List<ExpenseVoucherDto>();
            }

            var eff = branchAccess.EffectiveBranchId.Value;
            query = query.Where(v => v.BranchId == eff || (v.BranchId == null && v.CashBox != null && v.CashBox.BranchId == eff));
        }

        if (fromDate.HasValue)
        {
            var f = fromDate.Value.ToUniversalTime();
            query = query.Where(v => v.VoucherDate >= f);
        }

        if (toDate.HasValue)
        {
            var t = toDate.Value.ToUniversalTime();
            query = query.Where(v => v.VoucherDate <= t);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(v => v.ExpenseCategoryId == categoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim().ToUpper();
            query = query.Where(v => v.Status == s);
        }

        return await query
            .OrderByDescending(v => v.VoucherDate)
            .Select(v => new ExpenseVoucherDto(
                v.Id,
                v.VoucherNumber,
                v.VoucherDate,
                v.ExpenseCategoryId,
                v.ExpenseCategory != null ? v.ExpenseCategory.Name : string.Empty,
                v.CashBoxId,
                v.CashBox != null ? v.CashBox.Name : null,
                v.Amount,
                v.Currency,
                v.ExchangeRate,
                v.BaseCurrencyAmount,
                v.PaymentMethod,
                v.BeneficiaryName,
                v.Status,
                v.ApprovedBy,
                v.ApprovedAt,
                v.Notes,
                v.ReceiptReference,
                v.CreatedBy,
                v.CreatedAt,
                v.VoidedAt,
                v.VoidedByUserId,
                v.VoidReason
            ))
            .ToListAsync();
    }

    public async Task<ExpenseVoucherDto?> GetVoucherByIdAsync(Guid id)
    {
        var v = await _context.ExpenseVouchers
            .Include(x => x.ExpenseCategory)
            .Include(x => x.CashBox)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id);

        if (v == null) return null;

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(v.BranchId ?? v.CashBox?.BranchId, requireSingleBranch: false, allowAllBranchesMode: false);
            if (!branchAccess.Success)
            {
                return null;
            }
        }

        if (v == null) return null;

        return new ExpenseVoucherDto(
            v.Id,
            v.VoucherNumber,
            v.VoucherDate,
            v.ExpenseCategoryId,
            v.ExpenseCategory != null ? v.ExpenseCategory.Name : string.Empty,
            v.CashBoxId,
            v.CashBox != null ? v.CashBox.Name : null,
            v.Amount,
            v.Currency,
            v.ExchangeRate,
            v.BaseCurrencyAmount,
            v.PaymentMethod,
            v.BeneficiaryName,
            v.Status,
            v.ApprovedBy,
            v.ApprovedAt,
            v.Notes,
            v.ReceiptReference,
            v.CreatedBy,
            v.CreatedAt,
            v.VoidedAt,
            v.VoidedByUserId,
            v.VoidReason
        );
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> CreateVoucherAsync(CreateExpenseVoucherRequest request, string? createdBy)
    {
        if (request.Amount <= 0)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_INVALID_EXPENSE_AMOUNT", "EXPENSES");
        }

        ExpenseCategory? category = null;
        if (request.ExpenseCategoryId.HasValue && request.ExpenseCategoryId.Value != Guid.Empty)
        {
            category = await _context.ExpenseCategories.FindAsync(request.ExpenseCategoryId.Value);
            if (category == null || !category.IsActive)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_CATEGORY_INVALID", "EXPENSES");
            }
        }

        var tenantId = _context.CurrentTenantId;
        if (!tenantId.HasValue || tenantId.Value == Guid.Empty)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_TENANT_REQUIRED", "EXPENSES");
        }

        Guid? resolvedBranchId = null;
        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: true);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED", branchAccess.Domain ?? "BRANCH");
            }
            resolvedBranchId = branchAccess.EffectiveBranchId.Value;

            if (request.CashBoxId.HasValue && request.CashBoxId.Value != Guid.Empty)
            {
                var boxBranchId = await _context.CashBoxes
                    .AsNoTracking()
                    .Where(cb => cb.Id == request.CashBoxId.Value && cb.IsActive)
                    .Select(cb => cb.BranchId)
                    .FirstOrDefaultAsync();
                if (boxBranchId.HasValue && boxBranchId.Value != resolvedBranchId.Value)
                {
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_BRANCH_ACCESS_DENIED", "BRANCH");
                }
            }
        }

        var exchangeRate = request.ExchangeRate > 0 ? request.ExchangeRate : 1.0000m;
        var baseAmount = request.Amount * exchangeRate;
        var voucherNumber = await _sequenceGenerator.NextCodeAsync(tenantId.Value, SequenceEntityType.PaymentVoucher);

        var voucher = new ExpenseVoucher
        {
            BranchId = resolvedBranchId,
            VoucherNumber = voucherNumber,
            VoucherDate = DateTime.UtcNow,
            ExpenseCategoryId = category?.Id,
            CashBoxId = request.CashBoxId,
            Amount = request.Amount,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpper(),
            ExchangeRate = exchangeRate,
            BaseCurrencyAmount = baseAmount,
            PaymentMethod = request.PaymentMethod?.ToUpper() ?? "CASH",
            BeneficiaryName = request.BeneficiaryName?.Trim(),
            Status = "DRAFT",
            Notes = request.Notes?.Trim(),
            ReceiptReference = request.ReceiptReference?.Trim(),
            CreatedBy = createdBy ?? "System",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _context.ExpenseVouchers.Add(voucher);
        await _context.SaveChangesAsync();

        if (request.AutoApprove)
        {
            return await ApproveVoucherAsync(voucher.Id, new ApproveExpenseVoucherRequest(request.CashBoxId, request.Notes), createdBy);
        }

        var dto = new ExpenseVoucherDto(
            voucher.Id,
            voucher.VoucherNumber,
            voucher.VoucherDate,
            voucher.ExpenseCategoryId,
            category?.Name ?? string.Empty,
            voucher.CashBoxId,
            null,
            voucher.Amount,
            voucher.Currency,
            voucher.ExchangeRate,
            voucher.BaseCurrencyAmount,
            voucher.PaymentMethod,
            voucher.BeneficiaryName,
            voucher.Status,
            voucher.ApprovedBy,
            voucher.ApprovedAt,
            voucher.Notes,
            voucher.ReceiptReference,
            voucher.CreatedBy,
            voucher.CreatedAt
        );

        return ApiResponse<ExpenseVoucherDto>.Ok(dto);
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> UpdateVoucherAsync(Guid id, UpdateExpenseVoucherRequest request, string? updatedBy)
    {
        var voucher = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (voucher == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (voucher.Status != "DRAFT")
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_IN_DRAFT", "EXPENSES");
        }

        ExpenseCategory? category = null;
        if (request.ExpenseCategoryId.HasValue && request.ExpenseCategoryId.Value != Guid.Empty)
        {
            category = await _context.ExpenseCategories.FindAsync(request.ExpenseCategoryId.Value);
            if (category == null || !category.IsActive)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_CATEGORY_INVALID", "EXPENSES");
            }
        }

        var exchangeRate = request.ExchangeRate > 0 ? request.ExchangeRate : 1.0000m;
        voucher.ExpenseCategoryId = category?.Id;
        voucher.CashBoxId = request.CashBoxId;
        voucher.Amount = request.Amount;
        voucher.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "IQD" : request.Currency.Trim().ToUpper();
        voucher.ExchangeRate = exchangeRate;
        voucher.BaseCurrencyAmount = request.Amount * exchangeRate;
        voucher.PaymentMethod = request.PaymentMethod?.ToUpper() ?? "CASH";
        voucher.BeneficiaryName = request.BeneficiaryName?.Trim();
        voucher.Notes = request.Notes?.Trim();
        voucher.ReceiptReference = request.ReceiptReference?.Trim();
        voucher.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var dto = new ExpenseVoucherDto(
            voucher.Id,
            voucher.VoucherNumber,
            voucher.VoucherDate,
            voucher.ExpenseCategoryId,
            category?.Name ?? string.Empty,
            voucher.CashBoxId,
            voucher.CashBox?.Name,
            voucher.Amount,
            voucher.Currency,
            voucher.ExchangeRate,
            voucher.BaseCurrencyAmount,
            voucher.PaymentMethod,
            voucher.BeneficiaryName,
            voucher.Status,
            voucher.ApprovedBy,
            voucher.ApprovedAt,
            voucher.Notes,
            voucher.ReceiptReference,
            voucher.CreatedBy,
            voucher.CreatedAt
        );

        return ApiResponse<ExpenseVoucherDto>.Ok(dto);
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> ApproveVoucherAsync(Guid id, ApproveExpenseVoucherRequest request, string? approvedBy)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var voucher = await _context.ExpenseVouchers
                .Include(v => v.ExpenseCategory)
                .FirstOrDefaultAsync(v => v.Id == id);

            if (voucher == null)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
            }

            if (voucher.Status == "APPROVED")
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_ALREADY_APPROVED", "EXPENSES");
            }

            if (voucher.Status != "DRAFT")
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_CANNOT_BE_APPROVED", "EXPENSES");
            }

            var cashBoxId = request.CashBoxId ?? voucher.CashBoxId;
            var voucherCurrency = (voucher.Currency ?? "IQD").Trim().ToUpperInvariant();
            Guid? effectiveBranchId = voucher.BranchId;
            if (_branchContext != null)
            {
                var branchAccess = await _branchContext.ResolveBranchContextAsync(voucher.BranchId, requireSingleBranch: true);
                if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail(branchAccess.ErrorCode ?? "ERR_BRANCH_REQUIRED", branchAccess.Domain ?? "BRANCH");
                }
                effectiveBranchId = branchAccess.EffectiveBranchId.Value;
                voucher.BranchId ??= effectiveBranchId;
            }

            CashBox? cashBox = null;
            if (cashBoxId.HasValue && cashBoxId.Value != Guid.Empty)
            {
                cashBox = await _context.CashBoxes
                    .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {cashBoxId.Value} AND is_active = true FOR UPDATE")
                    .FirstOrDefaultAsync(cb => !voucher.TenantId.HasValue || cb.TenantId == voucher.TenantId.Value);

                if (cashBox != null && effectiveBranchId.HasValue && cashBox.BranchId.HasValue && cashBox.BranchId.Value != effectiveBranchId.Value)
                {
                    await transaction.RollbackAsync();
                    return ApiResponse<ExpenseVoucherDto>.Fail("ERR_BRANCH_ACCESS_DENIED", "BRANCH");
                }
            }
            else
            {
                var defaultBoxId = await _context.CashBoxes
                    .Where(cb => cb.IsActive &&
                                 (!voucher.TenantId.HasValue || cb.TenantId == voucher.TenantId.Value) &&
                                 (!effectiveBranchId.HasValue || cb.BranchId == effectiveBranchId.Value))
                    .OrderByDescending(cb => cb.Currency.ToUpper() == voucherCurrency)
                    .ThenByDescending(cb => cb.AccountType == "Cashbox")
                    .ThenByDescending(cb => cb.IsDefaultPos)
                    .ThenBy(cb => cb.Code)
                    .Select(cb => (Guid?)cb.Id)
                    .FirstOrDefaultAsync();

                if (defaultBoxId.HasValue)
                {
                    cashBox = await _context.CashBoxes
                        .FromSqlInterpolated($@"SELECT * FROM cash_boxes WHERE id = {defaultBoxId.Value} FOR UPDATE")
                        .FirstOrDefaultAsync();
                }
            }

            if (cashBox == null)
            {
                await transaction.RollbackAsync();
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_ACCOUNT_NOT_FOUND", "EXPENSES");
            }

            var boxCurrency = (cashBox.Currency ?? "IQD").Trim().ToUpperInvariant();
            if (boxCurrency != voucherCurrency)
            {
                await transaction.RollbackAsync();
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_CURRENCY_MISMATCH", "EXPENSES");
            }

            if (cashBox.CurrentBalance < voucher.Amount)
            {
                await transaction.RollbackAsync();
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_INSUFFICIENT_TREASURY_BALANCE", "EXPENSES");
            }

            // Deduct funds from CashBox & record TreasuryTransaction ledger entry
            var previousCashBoxBalance = cashBox.CurrentBalance;
            cashBox.CurrentBalance = Math.Round(cashBox.CurrentBalance - voucher.Amount, 4, MidpointRounding.AwayFromZero);
            cashBox.UpdatedAt = DateTime.UtcNow;

            voucher.CashBoxId = cashBox.Id;
            voucher.Status = "APPROVED";
            voucher.ApprovedBy = approvedBy ?? "Manager";
            voucher.ApprovedAt = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(request.Notes))
            {
                voucher.Notes = $"{voucher.Notes} | {request.Notes}".Trim(' ', '|');
            }
            voucher.UpdatedAt = DateTime.UtcNow;

            _context.TreasuryTransactions.Add(new TreasuryTransaction
            {
                TenantId = voucher.TenantId,
                BranchId = voucher.BranchId ?? cashBox.BranchId,
                CashBoxId = cashBox.Id,
                ExpenseVoucherId = voucher.Id,
                TransactionType = "PAYMENT",
                Amount = voucher.Amount,
                BalanceAfter = cashBox.CurrentBalance,
                ReferenceNumber = voucher.VoucherNumber,
                Notes = voucher.BeneficiaryName ?? voucher.Notes,
                CreatedBy = approvedBy ?? "Manager",
                CreatedAt = DateTimeOffset.UtcNow
            });

            // Audit Trail
            var auditLog = new AuditLog
            {
                TenantId = voucher.TenantId ?? cashBox.TenantId,
                UserId = approvedBy ?? "Manager",
                Username = approvedBy ?? "Manager",
                Action = "APPROVE",
                EntityName = "expense_vouchers",
                EntityId = voucher.Id.ToString(),
                OldValues = System.Text.Json.JsonSerializer.Serialize(new { status = "DRAFT", cashBoxBalance = previousCashBoxBalance }),
                NewValues = System.Text.Json.JsonSerializer.Serialize(new
                {
                    status = "APPROVED",
                    voucherNumber = voucher.VoucherNumber,
                    cashBoxName = cashBox.Name,
                    amount = voucher.Amount,
                    currency = voucherCurrency,
                    cashBoxBalance = cashBox.CurrentBalance,
                    beneficiaryName = voucher.BeneficiaryName,
                    notes = voucher.Notes
                }),
                Timestamp = DateTimeOffset.UtcNow
            };
            _context.AuditLogs.Add(auditLog);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var expTenantId = voucher.TenantId ?? _context.CurrentTenantId;
            if (_realtimePublisher != null && expTenantId.HasValue && expTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(expTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, voucher.Id.ToString());
            }

            var dto = new ExpenseVoucherDto(
                voucher.Id,
                voucher.VoucherNumber,
                voucher.VoucherDate,
                voucher.ExpenseCategoryId,
                voucher.ExpenseCategory?.Name ?? "مصروفات",
                voucher.CashBoxId,
                cashBox.Name,
                voucher.Amount,
                voucher.Currency,
                voucher.ExchangeRate,
                voucher.BaseCurrencyAmount,
                voucher.PaymentMethod,
                voucher.BeneficiaryName,
                voucher.Status,
                voucher.ApprovedBy,
                voucher.ApprovedAt,
                voucher.Notes,
                voucher.ReceiptReference,
                voucher.CreatedBy,
                voucher.CreatedAt
            );

            return ApiResponse<ExpenseVoucherDto>.Ok(dto);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to approve expense voucher {VoucherId}", id);
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_EXPENSE_APPROVAL_FAILED", "EXPENSES");
        }
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> RejectVoucherAsync(Guid id, string? rejectedBy, string? reason)
    {
        var voucher = await _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (voucher == null)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
        }

        if (voucher.Status != "DRAFT")
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_IN_DRAFT", "EXPENSES");
        }

        voucher.Status = "REJECTED";
        voucher.ApprovedBy = rejectedBy ?? "Supervisor";
        voucher.ApprovedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            voucher.Notes = $"{voucher.Notes} | سبب الرفض: {reason}".Trim(' ', '|');
        }
        voucher.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        var dto = new ExpenseVoucherDto(
            voucher.Id,
            voucher.VoucherNumber,
            voucher.VoucherDate,
            voucher.ExpenseCategoryId,
            voucher.ExpenseCategory?.Name ?? "",
            voucher.CashBoxId,
            voucher.CashBox?.Name,
            voucher.Amount,
            voucher.Currency,
            voucher.ExchangeRate,
            voucher.BaseCurrencyAmount,
            voucher.PaymentMethod,
            voucher.BeneficiaryName,
            voucher.Status,
            voucher.ApprovedBy,
            voucher.ApprovedAt,
            voucher.Notes,
            voucher.ReceiptReference,
            voucher.CreatedBy,
            voucher.CreatedAt
        );

        return ApiResponse<ExpenseVoucherDto>.Ok(dto);
    }

    public async Task<ApiResponse<ExpenseVoucherDto>> VoidVoucherAsync(Guid id, string? voidedBy, string? reason)
    {
        var trimmedReason = (reason ?? string.Empty).Trim();
        if (trimmedReason.Length < 3)
        {
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_REVERSAL_REASON_REQUIRED", "EXPENSES");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var voucher = await _context.ExpenseVouchers
                .Include(v => v.ExpenseCategory)
                .Include(v => v.CashBox)
                .FirstOrDefaultAsync(v => v.Id == id);

            if (voucher == null)
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_NOT_FOUND", "EXPENSES");
            }

            if (string.Equals(voucher.Status, "VOIDED", StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_ALREADY_VOIDED", "EXPENSES");
            }

            var previousStatus = voucher.Status;
            decimal? refundedAmount = null;
            decimal? updatedBalance = null;

            // Refund CashBox ONLY when a real treasury deduction was recorded for this voucher
            var recordedPayment = await _context.TreasuryTransactions
                .FirstOrDefaultAsync(t => t.ExpenseVoucherId == voucher.Id && t.TransactionType == "PAYMENT");

            var alreadyRefunded = await _context.TreasuryTransactions
                .AnyAsync(t => t.ExpenseVoucherId == voucher.Id && t.TransactionType == "REFUND");

            if (!alreadyRefunded && previousStatus == "APPROVED" && voucher.CashBoxId.HasValue)
            {
                var hasAuditDeduction = recordedPayment != null || await _context.AuditLogs.AnyAsync(a =>
                    a.EntityId == voucher.Id.ToString() && a.Action == "APPROVE");

                if (hasAuditDeduction)
                {
                    var cashBox = await _context.CashBoxes.FirstOrDefaultAsync(cb => cb.Id == voucher.CashBoxId.Value);
                    if (cashBox != null)
                    {
                        var amountToRefund = recordedPayment?.Amount ?? voucher.Amount;
                        cashBox.CurrentBalance += amountToRefund;
                        cashBox.UpdatedAt = DateTime.UtcNow;
                        refundedAmount = amountToRefund;
                        updatedBalance = cashBox.CurrentBalance;

                        _context.TreasuryTransactions.Add(new TreasuryTransaction
                        {
                            TenantId = voucher.TenantId,
                            BranchId = voucher.BranchId ?? cashBox.BranchId,
                            CashBoxId = cashBox.Id,
                            ExpenseVoucherId = voucher.Id,
                            TransactionType = "REFUND",
                            Amount = amountToRefund,
                            BalanceAfter = cashBox.CurrentBalance,
                            ReferenceNumber = voucher.VoucherNumber,
                            Notes = trimmedReason,
                            CreatedBy = voidedBy ?? "Admin",
                            CreatedAt = DateTimeOffset.UtcNow
                        });
                    }
                }
            }

            voucher.Status = "VOIDED";
            voucher.VoidedAt = DateTime.UtcNow;
            voucher.VoidedByUserId = voidedBy ?? "Admin";
            voucher.VoidReason = trimmedReason.Length > 500 ? trimmedReason[..500] : trimmedReason;
            voucher.UpdatedAt = DateTime.UtcNow;

            if (_auditLogService != null)
            {
                _auditLogService.QueueLog(
                    action: "VOID",
                    entityName: "expense_vouchers",
                    entityId: voucher.Id.ToString(),
                    oldValues: new { Status = previousStatus, Amount = voucher.Amount, VoucherNumber = voucher.VoucherNumber },
                    newValues: new { Status = "VOIDED", VoidReason = voucher.VoidReason, RefundedAmount = refundedAmount, CashBoxBalance = updatedBalance },
                    tenantIdOverride: voucher.TenantId,
                    userIdOverride: voidedBy ?? "Admin",
                    usernameOverride: voidedBy ?? "Admin");
            }
            else
            {
                _context.AuditLogs.Add(new AuditLog
                {
                    TenantId = voucher.TenantId,
                    UserId = voidedBy ?? "Admin",
                    Username = voidedBy ?? "Admin",
                    Action = "VOID",
                    EntityName = "expense_vouchers",
                    EntityId = voucher.Id.ToString(),
                    OldValues = System.Text.Json.JsonSerializer.Serialize(new { Status = previousStatus, Amount = voucher.Amount, VoucherNumber = voucher.VoucherNumber }),
                    NewValues = System.Text.Json.JsonSerializer.Serialize(new { Status = "VOIDED", VoidReason = voucher.VoidReason, RefundedAmount = refundedAmount, CashBoxBalance = updatedBalance }),
                    Timestamp = DateTimeOffset.UtcNow
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var voidTenantId = voucher.TenantId ?? _context.CurrentTenantId;
            if (_realtimePublisher != null && voidTenantId.HasValue && voidTenantId.Value != Guid.Empty)
            {
                await _realtimePublisher.PublishTenantEventAsync(voidTenantId.Value, RealtimeEventTypes.InvoiceOrTreasuryUpdated, voucher.Id.ToString());
            }

            var dto = new ExpenseVoucherDto(
                voucher.Id,
                voucher.VoucherNumber,
                voucher.VoucherDate,
                voucher.ExpenseCategoryId,
                voucher.ExpenseCategory?.Name ?? string.Empty,
                voucher.CashBoxId,
                voucher.CashBox?.Name,
                voucher.Amount,
                voucher.Currency,
                voucher.ExchangeRate,
                voucher.BaseCurrencyAmount,
                voucher.PaymentMethod,
                voucher.BeneficiaryName,
                voucher.Status,
                voucher.ApprovedBy,
                voucher.ApprovedAt,
                voucher.Notes,
                voucher.ReceiptReference,
                voucher.CreatedBy,
                voucher.CreatedAt,
                voucher.VoidedAt,
                voucher.VoidedByUserId,
                voucher.VoidReason
            );

            return ApiResponse<ExpenseVoucherDto>.Ok(dto);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Failed to void expense voucher {VoucherId}", id);
            return ApiResponse<ExpenseVoucherDto>.Fail("ERR_VOUCHER_VOID_FAILED", "EXPENSES");
        }
    }

    public async Task<ExpensesSummaryDto> GetSummaryAsync(DateTime? startDate, DateTime? endDate)
    {
        var start = startDate?.ToUniversalTime() ?? new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = endDate?.ToUniversalTime() ?? DateTime.UtcNow;

        var vouchersQuery = _context.ExpenseVouchers
            .Include(v => v.ExpenseCategory)
            .Include(v => v.CashBox)
            .Where(v => v.VoucherDate >= start && v.VoucherDate <= end)
            .AsQueryable();

        var pendingQuery = _context.ExpenseVouchers
            .Include(v => v.CashBox)
            .Where(v => v.Status == "DRAFT")
            .AsQueryable();

        if (_branchContext != null)
        {
            var branchAccess = await _branchContext.ResolveBranchContextAsync(requireSingleBranch: false, allowAllBranchesMode: false);
            if (!branchAccess.Success || !branchAccess.EffectiveBranchId.HasValue)
            {
                return new ExpensesSummaryDto(0m, 0m, 0, new List<CategoryExpenseSummaryDto>());
            }

            var eff = branchAccess.EffectiveBranchId.Value;
            vouchersQuery = vouchersQuery.Where(v => v.BranchId == eff || (v.BranchId == null && v.CashBox != null && v.CashBox.BranchId == eff));
            pendingQuery = pendingQuery.Where(v => v.BranchId == eff || (v.BranchId == null && v.CashBox != null && v.CashBox.BranchId == eff));
        }

        var approvedVouchers = await vouchersQuery
            .Where(v => v.Status == "APPROVED")
            .ToListAsync();

        var total = approvedVouchers.Sum(v => v.BaseCurrencyAmount);

        var byCat = approvedVouchers
            .GroupBy(v => new { Code = v.ExpenseCategory?.Code ?? "OTHER", Name = v.ExpenseCategory?.Name ?? "أخرى" })
            .Select(g => new CategoryExpenseSummaryDto(
                g.Key.Code,
                g.Key.Name,
                g.Sum(x => x.BaseCurrencyAmount),
                g.Count()
            ))
            .OrderByDescending(x => x.TotalAmount)
            .ToList();

        var pendingCount = await pendingQuery.CountAsync();

        return new ExpensesSummaryDto(
            TotalOperationalExpenses: total,
            ApprovedExpensesMonth: total,
            PendingExpensesCount: pendingCount,
            ByCategory: byCat
        );
    }
}
