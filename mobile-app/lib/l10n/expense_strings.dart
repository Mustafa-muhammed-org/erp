import 'package:flutter/widgets.dart';

class ExpenseStrings {
  final Locale locale;

  const ExpenseStrings(this.locale);

  bool get isAr => locale.languageCode.toLowerCase() == 'ar';

  static ExpenseStrings of(BuildContext context) {
    final locale = Localizations.maybeLocaleOf(context) ?? const Locale('ar');
    return ExpenseStrings(locale);
  }

  String get expensesNav => isAr ? 'المصاريف' : 'Expenses';
  String get screenTitle => isAr ? 'المصاريف التشغيلية وصافي الربح' : 'Operating Expenses & Net Profit';
  String get tabVouchers => isAr ? 'سندات الصرف' : 'Expense Vouchers';
  String get tabProfitability => isAr ? 'صافي الربح والتعادل' : 'Profitability & Break-Even';
  String get seedDefaultsBtn => isAr ? 'تحميل قالب المحروقات' : 'Seed Mahruqat Template';
  String get seedSuccess => isAr ? 'تم تحميل التصنيفات الافتراضية بنجاح' : 'Default categories seeded';
  String get newExpenseBtn => isAr ? 'سند مصروف جديد' : 'New Expense';
  String get refreshBtn => isAr ? 'تحديث' : 'Refresh';
  String get retryBtn => isAr ? 'إعادة المحاولة' : 'Retry';
  String get categoryLabel => isAr ? 'التصنيف' : 'Category';
  String get amountLabel => isAr ? 'المبلغ' : 'Amount';
  String get beneficiaryLabel => isAr ? 'المستفيد' : 'Beneficiary';
  String get notesLabel => isAr ? 'الملاحظات' : 'Notes';
  String get paymentSourceLabel => isAr ? 'مصدر الدفع' : 'Payment Source';
  String get shiftIdLabel => isAr ? 'معرف الوردية (لدرج الكاشير)' : 'Open Shift ID (Cash Drawer)';
  String get autoApproveLabel => isAr ? 'اعتماد فوري عند الحفظ' : 'Post & deduct immediately';
  String get saveBtn => isAr ? 'حفظ السند' : 'Save Voucher';
  String get cancelBtn => isAr ? 'إلغاء' : 'Cancel';
  String get approveBtn => isAr ? 'اعتماد' : 'Approve';
  String get reverseBtn => isAr ? 'عكس القيد' : 'Reverse';
  String get reversalTitle => isAr ? 'عكس قيد مصروف مرحّل' : 'Reverse Posted Expense';
  String get reversalReasonLabel => isAr ? 'سبب العكس (3 أحرف فأكثر)' : 'Reversal Reason (min 3 chars)';
  String get confirmReverseBtn => isAr ? 'ترحيل القيد العكسي' : 'Post Reversal';
  String get reverseSuccess => isAr ? 'تم إنشاء القيد العكسي واسترداد الرصيد' : 'Reversal entry posted';
  String get createSuccess => isAr ? 'تم تسجيل سند المصروف بنجاح' : 'Expense voucher created';
  String get approveSuccess => isAr ? 'تم اعتماد سند المصروف بنجاح' : 'Expense voucher approved';
  String get noVouchers => isAr ? 'لا توجد سندات مصاريف مسجلة' : 'No expense vouchers found';
  String get netSalesLabel => isAr ? 'صافي المبيعات' : 'Net Sales';
  String get grossProfitLabel => isAr ? 'مجمل الربح' : 'Gross Profit';
  String get operatingExpensesLabel => isAr ? 'المصاريف التشغيلية' : 'Operating Expenses';
  String get unlinkedLossesLabel => isAr ? 'خسائر مخزون/صلاحية' : 'Unlinked Losses';
  String get trueNetProfitLabel => isAr ? 'صافي الربح الحقيقي' : 'True Net Profit';
  String get dailyBurnLabel => isAr ? 'الحرق اليومي' : 'Daily Burn';
  String get breakEvenTargetLabel => isAr ? 'هدف التعادل' : 'Break-Even Target';
  String get breakEvenUnreachable => isAr ? 'تعادل غير متاح (هامش <= 0)' : 'Unreachable (margin <= 0)';
  String get topDriversTitle => isAr ? 'أكبر بنود المصاريف' : 'Top Cost Drivers';
  String get branchAllocationTitle => isAr ? 'توزيع الفروع' : 'Branch Cost Allocation';
  String get insightsTitle => isAr ? 'تنبيهات المحرك الذكي' : 'Smart Burn Insights';
  String get noInsights => isAr ? 'لا توجد انحرافات حرجة في المصاريف' : 'No critical burn anomalies';
  String get budgetsTitle => isAr ? 'الميزانيات الشهرية' : 'Monthly Budgets';
  String get statusApproved => isAr ? 'معتمد' : 'Approved';
  String get statusDraft => isAr ? 'مسودة' : 'Draft';
  String get statusReversed => isAr ? 'معكوس' : 'Reversed';
  String get statusReversal => isAr ? 'قيد عكسي' : 'Reversal';
  String get tabRecurring => isAr ? 'الدورية والثابتة' : 'Recurring';
  String get nextDueLabel => isAr ? 'الاستحقاق القادم' : 'Next Due';
  String get lastRunLabel => isAr ? 'آخر تنفيذ' : 'Last Executed';
  String get neverExecutedLabel => isAr ? 'لم يُنفذ بعد' : 'Not run yet';
  String get confirmPaymentBtn => isAr ? 'تأكيد الدفع' : 'Confirm Payment';
  String get executeNowBtn => isAr ? 'تنفيذ الآن' : 'Pay Now';
  String get recurringConfirmTitle => isAr ? 'تأكيد وتنفيذ المصروف الدوري' : 'Execute Recurring Schedule';
  String get recurringConfirmSuccess => isAr ? 'تم ترحيل المصروف وتحديث الاستحقاق القادم' : 'Payment posted and next due date renewed';
  String get noRecurringRules => isAr ? 'لا توجد مصاريف دورية مجدولة' : 'No recurring schedules found';
  String get dueBadge => isAr ? 'مستحق الدفع' : 'Due';
  String get scheduledBadge => isAr ? 'مجدول' : 'Scheduled';
  String get pausedBadge => isAr ? 'متوقف' : 'Paused';

  String scheduleLabel(String frequency, int? dayOfMonth, int? intervalDays) {
    switch (frequency) {
      case 'Weekly':
        return isAr ? 'أسبوعياً' : 'Weekly';
      case 'Yearly':
        return isAr ? 'سنوياً (${dayOfMonth ?? 1})' : 'Yearly (Day ${dayOfMonth ?? 1})';
      case 'CustomDays':
        return isAr ? 'كل ${intervalDays ?? 30} يوم' : 'Every ${intervalDays ?? 30} days';
      default:
        return isAr ? 'شهرياً - يوم ${dayOfMonth ?? 1}' : 'Monthly - Day ${dayOfMonth ?? 1}';
    }
  }

  String sourceLabel(String source) {
    switch (source) {
      case 'BankAccount':
        return isAr ? 'حساب بنكي' : 'Bank Account';
      case 'EWallet':
        return isAr ? 'محفظة إلكترونية' : 'E-Wallet';
      case 'OwnerLoan':
        return isAr ? 'سلفة مالك' : 'Owner Loan';
      case 'External':
        return isAr ? 'صرف خارجي' : 'External Direct';
      default:
        return isAr ? 'درج الكاشير' : 'Cash Drawer';
    }
  }

  String groupLabel(String groupType) {
    switch (groupType) {
      case 'Fixed':
        return isAr ? 'ثابتة' : 'Fixed';
      case 'Marketing':
        return isAr ? 'تسويق' : 'Marketing';
      case 'HiddenLoss':
        return isAr ? 'خسائر خفية' : 'Hidden Loss';
      default:
        return isAr ? 'متغيرة' : 'Variable';
    }
  }

  String formatInsight(String code, Map<String, dynamic> m) {
    switch (code) {
      case 'INSIGHT_BUDGET_EXCEEDED':
        return isAr
            ? 'تجاوزت ميزانية ${m['categoryName'] ?? ''} نسبة ${m['utilizationPercent'] ?? 0}%'
            : '${m['categoryName'] ?? ''} exceeded budget (${m['utilizationPercent'] ?? 0}%)';
      case 'INSIGHT_BUDGET_WARNING':
        return isAr
            ? 'ميزانية ${m['categoryName'] ?? ''} قاربت السقف عند ${m['utilizationPercent'] ?? 0}%'
            : '${m['categoryName'] ?? ''} approaching budget cap (${m['utilizationPercent'] ?? 0}%)';
      case 'INSIGHT_BURN_SPIKE':
        return isAr
            ? 'ارتفع الحرق اليومي بنسبة ${m['spikePercent'] ?? 0}%'
            : 'Daily burn spiked by ${m['spikePercent'] ?? 0}%';
      case 'INSIGHT_UNLINKED_LOSS':
        return isAr
            ? 'توجد خسائر تلف/جرد غير مرحلة بقيمة ${m['unlinkedLosses'] ?? 0}'
            : 'Unlinked inventory/expiry losses detected: ${m['unlinkedLosses'] ?? 0}';
      case 'INSIGHT_BELOW_BREAK_EVEN':
        return isAr
            ? 'الإيراد أقل من نقطة التعادل بمقدار ${m['gapAmount'] ?? 0}'
            : 'Revenue is ${m['gapAmount'] ?? 0} below break-even target';
      case 'INSIGHT_TOP_COST_DRIVER':
        return isAr
            ? 'أكبر مستنزف للتكاليف: ${m['categoryName'] ?? ''} (${m['sharePercent'] ?? 0}%)'
            : 'Top cost driver: ${m['categoryName'] ?? ''} (${m['sharePercent'] ?? 0}%)';
      default:
        return code;
    }
  }

  String errorForCode(String code) {
    switch (code) {
      case 'ERR_EXPENSE_DRAWER_CLOSED':
        return isAr
            ? 'يجب فتح وردية كاشير فعالة قبل الصرف من درج الكاشير.'
            : 'An open cashier shift is required to disburse from Cash Drawer.';
      case 'ERR_EXPENSE_ALREADY_REVERSED':
        return isAr ? 'تم عكس هذا المصروف مسبقاً.' : 'This expense entry has already been reversed.';
      case 'ERR_EXPENSE_LOCKED_PERIOD':
        return isAr
            ? 'الفترة المحاسبية مغلقة ولا يمكن تعديلها أو عكسها.'
            : 'The accounting period is locked and cannot be modified.';
      case 'ERR_EXPENSE_INVALID_ALLOCATION':
        return isAr
            ? 'نسب أو مبالغ توزيع الفروع لا تطابق الإجمالي.'
            : 'Branch allocation split does not equal voucher total / 100%.';
      case 'ERR_REVERSAL_REASON_REQUIRED':
        return isAr ? 'يرجى إدخال سبب العكس (3 أحرف فأكثر).' : 'Reversal reason (min 3 characters) is required.';
      case 'ERR_CONCURRENCY_LOCK_TIMEOUT':
        return isAr ? 'تعذر تأمين القفل المالي، حاول مرة أخرى.' : 'Treasury lock contention, please retry.';
      case 'ERR_RECURRING_NOT_FOUND':
        return isAr ? 'الجدولة الدورية غير موجودة.' : 'Recurring expense schedule not found.';
      case 'ERR_INVALID_RECURRING_AMOUNT':
        return isAr ? 'مبلغ المصروف الدوري غير صالح.' : 'Invalid recurring expense amount.';
      case 'ERR_RECURRING_CONFIRM_FAILED':
        return isAr ? 'تعذر ترحيل المصروف الدوري.' : 'Failed to execute recurring expense.';
      case 'ERR_NETWORK':
        return isAr ? 'تعذر الاتصال بالخادم.' : 'Network error connecting to server.';
      default:
        return code;
    }
  }
}
