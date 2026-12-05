import 'package:flutter/widgets.dart';

class BatchStrings {
  final Locale locale;

  const BatchStrings(this.locale);

  bool get isAr => locale.languageCode.toLowerCase() == 'ar';

  static BatchStrings of(BuildContext context) {
    final locale = Localizations.maybeLocaleOf(context) ?? const Locale('ar');
    return BatchStrings(locale);
  }

  String get expiryRadarTitle => isAr ? 'رادار الصلاحية والدفعات (FEFO)' : 'Expiry Radar & Batch Lots (FEFO)';
  String get expiryRadarNav => isAr ? 'الصلاحية' : 'Expiry';
  String get scanBatchesNow => isAr ? 'فحص الدفعات الآن' : 'Scan Batches Now';
  String get scanning => isAr ? 'جاري الفحص...' : 'Scanning...';
  String get kpiWarning => isAr ? 'تقارب الانتهاء (تحذير)' : 'Expiring Soon';
  String get kpiCritical => isAr ? 'دفعات حرجة' : 'Critical Batches';
  String get kpiExpired => isAr ? 'منتهية الصلاحية' : 'Expired Stock';
  String get kpiValueAtRisk => isAr ? 'القيمة المعرضة للخطر' : 'Value at Risk';
  String get filterAll => isAr ? 'الكل' : 'All';
  String get filterCritical => isAr ? 'حرج' : 'Critical';
  String get filterWarning => isAr ? 'قريب الانتهاء' : 'Warning';
  String get filterExpired => isAr ? 'منتهي الصلاحية' : 'Expired';
  String get filterQuarantined => isAr ? 'محجور' : 'Quarantined';
  String get searchPlaceholder => isAr ? 'بحث برقم الدفعة أو الصنف...' : 'Search batch # or product...';
  String get noBatchesFound => isAr ? 'لا توجد دفعات مطابقة' : 'No matching batches found';
  String get actionPromo => isAr ? 'عرض تصفية' : 'Clearance Offer';
  String get actionDispose => isAr ? 'إتلاف وشطب' : 'Write-Off / Scrap';
  String get pickBatchBtn => isAr ? 'اختيار الدفعة' : 'Select Batch';
  String get autoFefo => isAr ? 'تلقائي (FEFO الأقرب انتهاءً)' : 'Auto (FEFO Earliest Expiry)';
  String get confirm => isAr ? 'تأكيد' : 'Confirm';
  String get cancel => isAr ? 'إلغاء' : 'Cancel';
  String get discountPercentLabel => isAr ? 'نسبة الخصم (%)' : 'Discount Percentage (%)';
  String get bundleTagLabel => isAr ? 'وسم العرض (اختياري)' : 'Clearance Tag (optional)';
  String get disposeReasonLabel => isAr ? 'سبب الإتلاف' : 'Write-Off Reason';
  String get disposeReasonDefault => isAr ? 'إتلاف مخزون منتهي الصلاحية' : 'Expired Stock Write-Off';
  String get disposeSuccess => isAr ? 'تم إتلاف الدفعة وترحيل قيد الخسارة بنجاح' : 'Batch written off successfully';
  String get promoSuccess => isAr ? 'تم تطبيق خصم التصفية على الدفعة' : 'Clearance promo applied';
  String get expiredBadge => isAr ? 'منتهي الصلاحية' : 'EXPIRED';
  String get quarantinedBadge => isAr ? 'محجور' : 'QUARANTINED';
  String get criticalBadge => isAr ? 'حرج' : 'CRITICAL';
  String get warningBadge => isAr ? 'قريب الانتهاء' : 'WARNING';

  String daysLeft(int days) => isAr ? 'متبقي $days يوم' : '$days days left';
  String expiresToday() => isAr ? 'ينتهي اليوم' : 'Expires today';
  String expiredDaysAgo(int days) => isAr ? 'منتهي منذ $days يوم' : 'Expired $days days ago';

  String nearExpiryWarn(String productName, int days, String batch) => isAr
      ? 'تنبيه: الصنف ($productName) ينتهي خلال $days يوم (الدفعة $batch)'
      : 'Warning: $productName expires in $days days (Lot $batch)';

  String errorForCode(String code) {
    switch (code) {
      case 'ERR_BATCH_EXPIRED':
        return isAr
            ? 'هذه الدفعة منتهية الصلاحية ولا يمكن بيعها دون صلاحية التجاوز.'
            : 'This batch has expired and cannot be sold.';
      case 'ERR_BATCH_QUARANTINED':
        return isAr
            ? 'هذه الدفعة محجورة ولا يمكن صرفها أو بيعها.'
            : 'This batch is quarantined and cannot be sold.';
      case 'ERR_BATCH_EXPIRY_REQUIRED':
        return isAr ? 'تاريخ الانتهاء مطلوب للأصناف المتتبعة.' : 'Expiry date is required for expiry-tracked products.';
      case 'ERR_INSUFFICIENT_BATCH_STOCK':
        return isAr ? 'الكمية المتاحة في الدفعة لا تكفي للطلب.' : 'Insufficient available batch quantity.';
      case 'ERR_BATCH_ALREADY_DISPOSED':
        return isAr ? 'تم شطب وإتلاف هذه الدفعة مسبقاً.' : 'This batch has already been written off.';
      case 'ERR_BATCH_NOT_FOUND':
        return isAr ? 'لم يتم العثور على الدفعة المطلوبة.' : 'Batch lot not found.';
      case 'ERR_NETWORK':
        return isAr ? 'تعذر الاتصال بالخادم.' : 'Network error connecting to server.';
      default:
        return code;
    }
  }
}
