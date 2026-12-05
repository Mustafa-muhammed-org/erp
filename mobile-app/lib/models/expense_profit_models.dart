import 'package:decimal/decimal.dart';

Decimal parseSafeDecimal(dynamic raw) {
  if (raw == null) return Decimal.zero;
  if (raw is Decimal) return raw;
  return Decimal.tryParse(raw.toString()) ?? Decimal.zero;
}

class ExpenseCategoryModel {
  final String id;
  final String code;
  final String name;
  final String? nameAr;
  final String groupType;
  final bool isDefault;
  final Decimal monthlyBudgetCap;
  final Decimal totalSpent;
  final bool isActive;

  ExpenseCategoryModel({
    required this.id,
    required this.code,
    required this.name,
    this.nameAr,
    required this.groupType,
    required this.isDefault,
    required this.monthlyBudgetCap,
    required this.totalSpent,
    required this.isActive,
  });

  factory ExpenseCategoryModel.fromJson(Map<String, dynamic> json) {
    return ExpenseCategoryModel(
      id: json['id']?.toString() ?? '',
      code: json['code']?.toString() ?? '',
      name: json['name']?.toString() ?? '',
      nameAr: json['nameAr']?.toString(),
      groupType: json['groupType']?.toString() ?? 'Variable',
      isDefault: json['isDefault'] == true,
      monthlyBudgetCap: parseSafeDecimal(json['monthlyBudgetCap'] ?? json['budgetLimit']),
      totalSpent: parseSafeDecimal(json['totalSpent']),
      isActive: json['isActive'] != false,
    );
  }
}

class ExpenseAllocationModel {
  final String id;
  final String branchId;
  final String branchName;
  final Decimal allocatedAmount;
  final Decimal allocationPercentage;

  ExpenseAllocationModel({
    required this.id,
    required this.branchId,
    required this.branchName,
    required this.allocatedAmount,
    required this.allocationPercentage,
  });

  factory ExpenseAllocationModel.fromJson(Map<String, dynamic> json) {
    return ExpenseAllocationModel(
      id: json['id']?.toString() ?? '',
      branchId: json['branchId']?.toString() ?? '',
      branchName: json['branchName']?.toString() ?? '',
      allocatedAmount: parseSafeDecimal(json['allocatedAmount']),
      allocationPercentage: parseSafeDecimal(json['allocationPercentage']),
    );
  }
}

class ExpenseBudgetStatusModel {
  final String categoryId;
  final String categoryCode;
  final String categoryName;
  final String groupType;
  final String? branchId;
  final String? branchName;
  final Decimal limitAmount;
  final Decimal warningThresholdPercent;
  final Decimal spentThisMonth;
  final Decimal utilizationPercent;
  final bool isWarning;
  final bool isExceeded;

  ExpenseBudgetStatusModel({
    required this.categoryId,
    required this.categoryCode,
    required this.categoryName,
    required this.groupType,
    this.branchId,
    this.branchName,
    required this.limitAmount,
    required this.warningThresholdPercent,
    required this.spentThisMonth,
    required this.utilizationPercent,
    required this.isWarning,
    required this.isExceeded,
  });

  factory ExpenseBudgetStatusModel.fromJson(Map<String, dynamic> json) {
    return ExpenseBudgetStatusModel(
      categoryId: json['categoryId']?.toString() ?? '',
      categoryCode: json['categoryCode']?.toString() ?? '',
      categoryName: json['categoryName']?.toString() ?? '',
      groupType: json['groupType']?.toString() ?? 'Variable',
      branchId: json['branchId']?.toString(),
      branchName: json['branchName']?.toString(),
      limitAmount: parseSafeDecimal(json['limitAmount']),
      warningThresholdPercent: parseSafeDecimal(json['warningThresholdPercent']),
      spentThisMonth: parseSafeDecimal(json['spentThisMonth']),
      utilizationPercent: parseSafeDecimal(json['utilizationPercent']),
      isWarning: json['isWarning'] == true,
      isExceeded: json['isExceeded'] == true,
    );
  }
}

class ExpenseVoucherModel {
  final String id;
  final String voucherNumber;
  final String voucherDate;
  final String? expenseCategoryId;
  final String categoryCode;
  final String categoryName;
  final String groupType;
  final String? branchId;
  final String? cashBoxId;
  final String? cashBoxName;
  final Decimal amount;
  final String currency;
  final String paymentMethod;
  final String paymentSource;
  final String? shiftId;
  final String? reversalOfExpenseId;
  final String? beneficiaryName;
  final String status;
  final String? notes;
  final String? voidReason;
  final List<ExpenseAllocationModel> allocations;
  final ExpenseBudgetStatusModel? budgetAlert;

  ExpenseVoucherModel({
    required this.id,
    required this.voucherNumber,
    required this.voucherDate,
    this.expenseCategoryId,
    required this.categoryCode,
    required this.categoryName,
    required this.groupType,
    this.branchId,
    this.cashBoxId,
    this.cashBoxName,
    required this.amount,
    required this.currency,
    required this.paymentMethod,
    required this.paymentSource,
    this.shiftId,
    this.reversalOfExpenseId,
    this.beneficiaryName,
    required this.status,
    this.notes,
    this.voidReason,
    required this.allocations,
    this.budgetAlert,
  });

  factory ExpenseVoucherModel.fromJson(Map<String, dynamic> json) {
    final allocList = json['allocations'] is List
        ? (json['allocations'] as List)
            .map((e) => ExpenseAllocationModel.fromJson(Map<String, dynamic>.from(e as Map)))
            .toList()
        : <ExpenseAllocationModel>[];

    final alert = json['budgetAlert'] is Map
        ? ExpenseBudgetStatusModel.fromJson(Map<String, dynamic>.from(json['budgetAlert'] as Map))
        : null;

    return ExpenseVoucherModel(
      id: json['id']?.toString() ?? '',
      voucherNumber: json['voucherNumber']?.toString() ?? '',
      voucherDate: json['voucherDate']?.toString() ?? json['createdAt']?.toString() ?? '',
      expenseCategoryId: json['expenseCategoryId']?.toString(),
      categoryCode: json['categoryCode']?.toString() ?? '',
      categoryName: json['categoryName']?.toString() ?? '',
      groupType: json['groupType']?.toString() ?? 'Variable',
      branchId: json['branchId']?.toString(),
      cashBoxId: json['cashBoxId']?.toString(),
      cashBoxName: json['cashBoxName']?.toString(),
      amount: parseSafeDecimal(json['amount']),
      currency: json['currency']?.toString() ?? 'IQD',
      paymentMethod: json['paymentMethod']?.toString() ?? 'CASH',
      paymentSource: json['paymentSource']?.toString() ?? 'CashDrawer',
      shiftId: json['shiftId']?.toString(),
      reversalOfExpenseId: json['reversalOfExpenseId']?.toString(),
      beneficiaryName: json['beneficiaryName']?.toString(),
      status: json['status']?.toString() ?? 'DRAFT',
      notes: json['notes']?.toString(),
      voidReason: json['voidReason']?.toString(),
      allocations: allocList,
      budgetAlert: alert,
    );
  }
}

class ProfitabilityTopCategoryModel {
  final String categoryCode;
  final String categoryName;
  final String groupType;
  final Decimal amount;
  final Decimal sharePercent;

  ProfitabilityTopCategoryModel({
    required this.categoryCode,
    required this.categoryName,
    required this.groupType,
    required this.amount,
    required this.sharePercent,
  });

  factory ProfitabilityTopCategoryModel.fromJson(Map<String, dynamic> json) {
    return ProfitabilityTopCategoryModel(
      categoryCode: json['categoryCode']?.toString() ?? '',
      categoryName: json['categoryName']?.toString() ?? '',
      groupType: json['groupType']?.toString() ?? 'Variable',
      amount: parseSafeDecimal(json['amount']),
      sharePercent: parseSafeDecimal(json['sharePercent']),
    );
  }
}

class ProfitabilityBranchBreakdownModel {
  final String branchName;
  final Decimal allocatedAmount;
  final Decimal unallocatedDirectAmount;
  final Decimal totalAmount;

  ProfitabilityBranchBreakdownModel({
    required this.branchName,
    required this.allocatedAmount,
    required this.unallocatedDirectAmount,
    required this.totalAmount,
  });

  factory ProfitabilityBranchBreakdownModel.fromJson(Map<String, dynamic> json) {
    return ProfitabilityBranchBreakdownModel(
      branchName: json['branchName']?.toString() ?? '',
      allocatedAmount: parseSafeDecimal(json['allocatedAmount']),
      unallocatedDirectAmount: parseSafeDecimal(json['unallocatedDirectAmount']),
      totalAmount: parseSafeDecimal(json['totalAmount']),
    );
  }
}

class ProfitabilityReportModel {
  final Decimal grossSales;
  final Decimal netSalesExclTax;
  final Decimal collectedSales;
  final Decimal creditAndInstallmentSales;
  final Decimal totalCogs;
  final Decimal grossProfit;
  final Decimal grossMarginPercent;
  final Decimal fixedExpenses;
  final Decimal variableExpenses;
  final Decimal marketingExpenses;
  final Decimal hiddenLossExpenses;
  final Decimal totalOperatingExpenses;
  final Decimal totalUnlinkedLosses;
  final Decimal trueNetProfit;
  final Decimal netProfitMarginPercent;
  final Decimal dailyBurnRate;
  final Decimal monthlyBurnRate;
  final Decimal contributionMarginRatioPercent;
  final Decimal? breakEvenRevenueTarget;
  final Decimal breakEvenProgressPercent;
  final bool breakEvenReached;
  final List<ProfitabilityTopCategoryModel> topCategories;
  final List<ProfitabilityBranchBreakdownModel> branchBreakdown;

  ProfitabilityReportModel({
    required this.grossSales,
    required this.netSalesExclTax,
    required this.collectedSales,
    required this.creditAndInstallmentSales,
    required this.totalCogs,
    required this.grossProfit,
    required this.grossMarginPercent,
    required this.fixedExpenses,
    required this.variableExpenses,
    required this.marketingExpenses,
    required this.hiddenLossExpenses,
    required this.totalOperatingExpenses,
    required this.totalUnlinkedLosses,
    required this.trueNetProfit,
    required this.netProfitMarginPercent,
    required this.dailyBurnRate,
    required this.monthlyBurnRate,
    required this.contributionMarginRatioPercent,
    this.breakEvenRevenueTarget,
    required this.breakEvenProgressPercent,
    required this.breakEvenReached,
    required this.topCategories,
    required this.branchBreakdown,
  });

  factory ProfitabilityReportModel.fromJson(Map<String, dynamic> json) {
    final topList = json['topCategories'] is List
        ? (json['topCategories'] as List)
            .map((e) => ProfitabilityTopCategoryModel.fromJson(Map<String, dynamic>.from(e as Map)))
            .toList()
        : <ProfitabilityTopCategoryModel>[];
    final branchList = json['branchBreakdown'] is List
        ? (json['branchBreakdown'] as List)
            .map((e) => ProfitabilityBranchBreakdownModel.fromJson(Map<String, dynamic>.from(e as Map)))
            .toList()
        : <ProfitabilityBranchBreakdownModel>[];

    return ProfitabilityReportModel(
      grossSales: parseSafeDecimal(json['grossSales']),
      netSalesExclTax: parseSafeDecimal(json['netSalesExclTax']),
      collectedSales: parseSafeDecimal(json['collectedSales']),
      creditAndInstallmentSales: parseSafeDecimal(json['creditAndInstallmentSales']),
      totalCogs: parseSafeDecimal(json['totalCogs']),
      grossProfit: parseSafeDecimal(json['grossProfit']),
      grossMarginPercent: parseSafeDecimal(json['grossMarginPercent']),
      fixedExpenses: parseSafeDecimal(json['fixedExpenses']),
      variableExpenses: parseSafeDecimal(json['variableExpenses']),
      marketingExpenses: parseSafeDecimal(json['marketingExpenses']),
      hiddenLossExpenses: parseSafeDecimal(json['hiddenLossExpenses']),
      totalOperatingExpenses: parseSafeDecimal(json['totalOperatingExpenses']),
      totalUnlinkedLosses: parseSafeDecimal(json['totalUnlinkedLosses']),
      trueNetProfit: parseSafeDecimal(json['trueNetProfit']),
      netProfitMarginPercent: parseSafeDecimal(json['netProfitMarginPercent']),
      dailyBurnRate: parseSafeDecimal(json['dailyBurnRate']),
      monthlyBurnRate: parseSafeDecimal(json['monthlyBurnRate']),
      contributionMarginRatioPercent: parseSafeDecimal(json['contributionMarginRatioPercent']),
      breakEvenRevenueTarget: json['breakEvenRevenueTarget'] != null
          ? parseSafeDecimal(json['breakEvenRevenueTarget'])
          : null,
      breakEvenProgressPercent: parseSafeDecimal(json['breakEvenProgressPercent']),
      breakEvenReached: json['breakEvenReached'] == true,
      topCategories: topList,
      branchBreakdown: branchList,
    );
  }
}

class ProfitabilityInsightModel {
  final String code;
  final String severity;
  final String categoryCode;
  final Map<String, dynamic> metrics;

  ProfitabilityInsightModel({
    required this.code,
    required this.severity,
    required this.categoryCode,
    required this.metrics,
  });

  factory ProfitabilityInsightModel.fromJson(Map<String, dynamic> json) {
    return ProfitabilityInsightModel(
      code: json['code']?.toString() ?? '',
      severity: json['severity']?.toString() ?? 'INFO',
      categoryCode: json['categoryCode']?.toString() ?? '',
      metrics: json['metrics'] is Map
          ? Map<String, dynamic>.from(json['metrics'] as Map)
          : <String, dynamic>{},
    );
  }
}

/// Formats an ISO date or UTC timestamp cleanly as DD/MM/YYYY with ASCII digits (0-9).
String formatDueDateDDMMYYYY(String? rawIso) {
  if (rawIso == null || rawIso.trim().isEmpty) return '';
  final trimmed = rawIso.trim();
  final midnightMatch = RegExp(
    r'^(\d{4})-(\d{2})-(\d{2})(?:$|T00:00:00(?:\.\d+)?(?:Z|[+-]00:00)?$)',
  ).firstMatch(trimmed);
  if (midnightMatch != null) {
    return '${midnightMatch.group(3)}/${midnightMatch.group(2)}/${midnightMatch.group(1)}';
  }
  final parsed = DateTime.tryParse(trimmed);
  if (parsed == null) return trimmed;
  final baghdad = parsed.toUtc().add(const Duration(hours: 3));
  final dd = baghdad.day.toString().padLeft(2, '0');
  final mm = baghdad.month.toString().padLeft(2, '0');
  final yyyy = baghdad.year.toString().padLeft(4, '0');
  return '$dd/$mm/$yyyy';
}

class RecurringExpenseModel {
  final String id;
  final String title;
  final String category;
  final Decimal amount;
  final String frequency;
  final int? dayOfMonth;
  final int? dayOfWeek;
  final int? intervalDays;
  final String nextDueDate;
  final String? lastExecutedDate;
  final String executionMode;
  final bool isActive;
  final bool isDue;
  final Decimal projectedMonthlyAmount;
  final bool exceedsMonthlyCap;
  final String? notes;

  RecurringExpenseModel({
    required this.id,
    required this.title,
    required this.category,
    required this.amount,
    required this.frequency,
    this.dayOfMonth,
    this.dayOfWeek,
    this.intervalDays,
    required this.nextDueDate,
    this.lastExecutedDate,
    required this.executionMode,
    required this.isActive,
    required this.isDue,
    required this.projectedMonthlyAmount,
    required this.exceedsMonthlyCap,
    this.notes,
  });

  factory RecurringExpenseModel.fromJson(Map<String, dynamic> json) {
    return RecurringExpenseModel(
      id: json['id']?.toString() ?? '',
      title: json['title']?.toString() ?? '',
      category: json['category']?.toString() ?? '',
      amount: parseSafeDecimal(json['amount']),
      frequency: json['frequency']?.toString() ?? 'Monthly',
      dayOfMonth: (json['dayOfMonth'] as num?)?.toInt(),
      dayOfWeek: (json['dayOfWeek'] as num?)?.toInt(),
      intervalDays: (json['intervalDays'] as num?)?.toInt(),
      nextDueDate: json['nextDueDate']?.toString() ?? '',
      lastExecutedDate: (json['lastExecutedDate'] ?? json['lastRunDate'])?.toString(),
      executionMode: json['executionMode']?.toString() ?? 'RemindAndConfirm',
      isActive: json['isActive'] != false,
      isDue: json['isDue'] == true,
      projectedMonthlyAmount: parseSafeDecimal(json['projectedMonthlyAmount']),
      exceedsMonthlyCap: json['exceedsMonthlyCap'] == true,
      notes: json['notes']?.toString(),
    );
  }
}
