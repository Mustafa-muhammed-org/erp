import 'package:flutter/widgets.dart';

class RepairStrings {
  final Locale locale;

  const RepairStrings(this.locale);

  bool get isAr => locale.languageCode.toLowerCase() == 'ar';

  static RepairStrings of(BuildContext context) {
    final locale = Localizations.maybeLocaleOf(context) ?? const Locale('ar');
    return RepairStrings(locale);
  }

  String get repairNav => isAr ? 'الصيانة' : 'Repairs';
  String get screenTitle => isAr ? 'ورشة الصيانة والإصلاح' : 'Repair & Maintenance Workshop';
  String get refreshBtn => isAr ? 'تحديث' : 'Refresh';
  String get retryBtn => isAr ? 'إعادة المحاولة' : 'Retry';
  String get newTicketBtn => isAr ? 'تذكرة صيانة جديدة' : 'New Repair Ticket';
  String get saveBtn => isAr ? 'حفظ' : 'Save';
  String get cancelBtn => isAr ? 'إلغاء' : 'Cancel';
  String get emptyTickets => isAr ? 'لا توجد تذاكر صيانة' : 'No repair tickets found';
  String get selectTicketHint => isAr ? 'اختر تذكرة لعرض التفاصيل' : 'Select a ticket to inspect details';
  String get openTicketsKpi => isAr ? 'تذاكر نشطة' : 'Open Tickets';
  String get readyPickupKpi => isAr ? 'جاهز للتسليم' : 'Ready';
  String get revenueKpi => isAr ? 'إيراد الصيانة' : 'Repair Revenue';
  String get partsCostKpi => isAr ? 'تكلفة القطع' : 'Parts Cost';
  String get netMarginKpi => isAr ? 'صافي الهامش' : 'Net Margin';
  String get customerNameLabel => isAr ? 'اسم العميل' : 'Customer Name';
  String get customerPhoneLabel => isAr ? 'رقم الهاتف' : 'Phone Number';
  String get deviceNameLabel => isAr ? 'الجهاز' : 'Device';
  String get deviceModelLabel => isAr ? 'الموديل' : 'Model';
  String get serialNumberLabel => isAr ? 'السيريال' : 'Serial No';
  String get technicianLabel => isAr ? 'الفني' : 'Technician';
  String get issueLabel => isAr ? 'وصف العطل' : 'Issue Description';
  String get estimatedCostLabel => isAr ? 'التكلفة التقديرية' : 'Estimated Cost';
  String get laborFeeLabel => isAr ? 'المصنعية' : 'Labor Fee';
  String get partsChargeLabel => isAr ? 'القطع' : 'Parts Charge';
  String get totalDueLabel => isAr ? 'الإجمالي المستحق' : 'Total Due';
  String get sparePartsTitle => isAr ? 'قطع الغيار المصروفة' : 'Consumed Spare Parts';
  String get reversePartBtn => isAr ? 'عكس وإرجاع' : 'Reverse Part';
  String get deliverAndPayBtn => isAr ? 'تسليم وتحصيل' : 'Deliver & Collect';
  String get cancelTicketBtn => isAr ? 'إلغاء التذكرة' : 'Cancel Ticket';
  String get paymentMethodLabel => isAr ? 'طريقة الدفع' : 'Payment Method';
  String get shiftIdLabel => isAr ? 'رمز الوردية (اختياري)' : 'Shift Code (Optional)';
  String get reasonLabel => isAr ? 'السبب (3 أحرف فأكثر)' : 'Reason (min 3 chars)';
  String get createSuccess => isAr ? 'تم فتح تذكرة الصيانة بنجاح' : 'Repair ticket created';
  String get statusSuccess => isAr ? 'تم تحديث حالة التذكرة' : 'Ticket status updated';
  String get partReversedSuccess => isAr ? 'تم عكس قيد القطعة وإعادتها للمخزون' : 'Part issue reversed';
  String get deliveredSuccess => isAr ? 'تم التسليم والتحصيل بنجاح' : 'Delivered and paid';
  String get cancelledSuccess => isAr ? 'تم إلغاء التذكرة وإرجاع القطع' : 'Ticket cancelled';

  String statusLabel(String status) {
    switch (status) {
      case 'ALL':
        return isAr ? 'الكل' : 'All';
      case 'Received':
        return isAr ? 'مستلم' : 'Received';
      case 'InProgress':
        return isAr ? 'قيد الصيانة' : 'In Progress';
      case 'AwaitingApproval':
        return isAr ? 'بانتظار الموافقة' : 'Awaiting Approval';
      case 'ReadyForPickup':
        return isAr ? 'جاهز للاستلام' : 'Ready for Pickup';
      case 'Delivered':
        return isAr ? 'تم التسليم' : 'Delivered';
      case 'Cancelled':
        return isAr ? 'ملغي' : 'Cancelled';
      default:
        return status;
    }
  }

  String errorForCode(String code) {
    switch (code) {
      case 'ERR_REPAIR_NOT_FOUND':
        return isAr ? 'تذكرة الصيانة غير موجودة.' : 'Repair ticket not found.';
      case 'ERR_REPAIR_ALREADY_DELIVERED':
        return isAr ? 'التذكرة مسلمة ومدفوعة مسبقاً.' : 'Ticket is already delivered and paid.';
      case 'ERR_REPAIR_DRAWER_CLOSED':
        return isAr ? 'يجب فتح وردية كاشير فعالة قبل التحصيل.' : 'Open a cashier shift before collecting cash.';
      case 'ERR_INSUFFICIENT_STOCK':
        return isAr ? 'رصيد قطعة الغيار غير كافٍ في المستودع.' : 'Insufficient spare part stock.';
      case 'ERR_REPAIR_DISCOUNT_EXCEEDS_TOTAL':
        return isAr ? 'الخصم يتجاوز مجموع القطع والمصنعية.' : 'Discount exceeds parts plus labor fee.';
      case 'ERR_REPAIR_REASON_REQUIRED':
        return isAr ? 'يرجى كتابة سبب واضح (3 أحرف على الأقل).' : 'Clear reason (min 3 chars) required.';
      case 'ERR_CONCURRENCY_LOCK_TIMEOUT':
        return isAr ? 'التذكرة أو المخزون قيد المعالجة الآن، حاول مجدداً.' : 'Concurrency lock contention; retry shortly.';
      case 'ERR_NETWORK':
        return isAr ? 'تعذر الاتصال بالخادم.' : 'Cannot reach server.';
      default:
        return code;
    }
  }
}
