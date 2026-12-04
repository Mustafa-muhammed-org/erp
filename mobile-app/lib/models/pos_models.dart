import 'package:decimal/decimal.dart';

Decimal _parseDecimal(dynamic raw) {
  if (raw == null) return Decimal.zero;
  if (raw is Decimal) return raw;
  return Decimal.tryParse(raw.toString()) ?? Decimal.zero;
}

class ProductItem {
  final String id;
  final String nameAr;
  final String nameEn;
  final String sku;
  final String barcode;
  final Decimal sellingPriceDecimal;
  final Decimal costPriceDecimal;
  final double stock;
  final String category;
  final String unit;
  final bool isWeighted;
  final bool hasExpiryDate;
  final String? nearestExpiryDate;
  final int? nearestExpiryDaysRemaining;
  final bool hasCriticalExpiry;
  final Decimal? activeClearanceDiscountPercent;
  final String? clearanceBundleTag;

  double get sellingPrice => sellingPriceDecimal.toDouble();
  double get costPrice => costPriceDecimal.toDouble();

  ProductItem({
    required this.id,
    required this.nameAr,
    required this.nameEn,
    required this.sku,
    required this.barcode,
    Decimal? sellingPriceDecimal,
    Decimal? costPriceDecimal,
    double sellingPrice = 0.0,
    double costPrice = 0.0,
    required this.stock,
    required this.category,
    this.unit = 'قطعة',
    this.isWeighted = false,
    this.hasExpiryDate = false,
    this.nearestExpiryDate,
    this.nearestExpiryDaysRemaining,
    this.hasCriticalExpiry = false,
    this.activeClearanceDiscountPercent,
    this.clearanceBundleTag,
  })  : sellingPriceDecimal = sellingPriceDecimal ?? Decimal.parse(sellingPrice.toString()),
        costPriceDecimal = costPriceDecimal ?? Decimal.parse(costPrice.toString());

  factory ProductItem.fromJson(Map<String, dynamic> json) {
    final rawPrice = json['retailPrice'] ?? json['sellingPrice'] ?? json['price'];
    final rawCost = json['costPrice'];
    final rawClearance = json['activeClearanceDiscountPercent'];
    return ProductItem(
      id: json['id']?.toString() ?? '',
      nameAr: json['nameAr']?.toString() ?? json['name']?.toString() ?? '',
      nameEn: json['nameEn']?.toString() ?? json['name']?.toString() ?? '',
      sku: json['sku']?.toString() ?? '',
      barcode: json['barcode']?.toString() ?? '',
      sellingPriceDecimal: _parseDecimal(rawPrice),
      costPriceDecimal: _parseDecimal(rawCost),
      stock: (json['availableStock'] as num?)?.toDouble() ?? (json['stock'] as num?)?.toDouble() ?? 0.0,
      category: json['categoryName']?.toString() ?? json['category']?.toString() ?? 'عام',
      unit: json['unitOfMeasure']?.toString() ?? json['unit']?.toString() ?? 'قطعة',
      isWeighted: json['isWeighted'] == true || ((json['unitOfMeasure'] ?? json['unit'])?.toString().contains('كغ') ?? false),
      hasExpiryDate: json['hasExpiryDate'] == true,
      nearestExpiryDate: json['nearestExpiryDate']?.toString(),
      nearestExpiryDaysRemaining: (json['nearestExpiryDaysRemaining'] as num?)?.toInt(),
      hasCriticalExpiry: json['hasCriticalExpiry'] == true,
      activeClearanceDiscountPercent: rawClearance != null ? _parseDecimal(rawClearance) : null,
      clearanceBundleTag: json['clearanceBundleTag']?.toString(),
    );
  }

  Map<String, dynamic> toJson() {
    return {
      'id': id,
      'nameAr': nameAr,
      'nameEn': nameEn,
      'sku': sku,
      'barcode': barcode,
      'sellingPrice': sellingPriceDecimal.toString(),
      'costPrice': costPriceDecimal.toString(),
      'stock': stock,
      'category': category,
      'unit': unit,
      'isWeighted': isWeighted,
      'hasExpiryDate': hasExpiryDate,
      'nearestExpiryDate': nearestExpiryDate,
      'nearestExpiryDaysRemaining': nearestExpiryDaysRemaining,
      'hasCriticalExpiry': hasCriticalExpiry,
      'activeClearanceDiscountPercent': activeClearanceDiscountPercent?.toString(),
      'clearanceBundleTag': clearanceBundleTag,
    };
  }
}

class InventoryBatchModel {
  final String id;
  final String warehouseId;
  final String warehouseName;
  final String productId;
  final String productSku;
  final String productName;
  final Decimal productSellingPrice;
  final String batchNumber;
  final String? barcode;
  final String expiryDate;
  final int daysRemaining;
  final double initialQuantity;
  final double remainingQuantity;
  final double reservedQuantity;
  final double availableQuantity;
  final Decimal unitCost;
  final Decimal costValueAtRisk;
  final String status;
  final String alertLevel;
  final Decimal? clearanceDiscountPercent;
  final String? clearanceBundleTag;
  final String? supplierId;
  final String? supplierName;

  InventoryBatchModel({
    required this.id,
    required this.warehouseId,
    required this.warehouseName,
    required this.productId,
    required this.productSku,
    required this.productName,
    required this.productSellingPrice,
    required this.batchNumber,
    this.barcode,
    required this.expiryDate,
    required this.daysRemaining,
    required this.initialQuantity,
    required this.remainingQuantity,
    required this.reservedQuantity,
    required this.availableQuantity,
    required this.unitCost,
    required this.costValueAtRisk,
    required this.status,
    required this.alertLevel,
    this.clearanceDiscountPercent,
    this.clearanceBundleTag,
    this.supplierId,
    this.supplierName,
  });

  bool get isExpired => status == 'Expired' || daysRemaining < 0;
  bool get isQuarantined => status == 'Quarantined';

  factory InventoryBatchModel.fromJson(Map<String, dynamic> json) {
    final rawClearance = json['clearanceDiscountPercent'];
    return InventoryBatchModel(
      id: json['id']?.toString() ?? '',
      warehouseId: json['warehouseId']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      productId: json['productId']?.toString() ?? '',
      productSku: json['productSku']?.toString() ?? '',
      productName: json['productName']?.toString() ?? '',
      productSellingPrice: _parseDecimal(json['productSellingPrice']),
      batchNumber: json['batchNumber']?.toString() ?? '',
      barcode: json['barcode']?.toString(),
      expiryDate: json['expiryDate']?.toString() ?? '',
      daysRemaining: (json['daysRemaining'] as num?)?.toInt() ?? 0,
      initialQuantity: (json['initialQuantity'] as num?)?.toDouble() ?? 0.0,
      remainingQuantity: (json['remainingQuantity'] as num?)?.toDouble() ?? 0.0,
      reservedQuantity: (json['reservedQuantity'] as num?)?.toDouble() ?? 0.0,
      availableQuantity: (json['availableQuantity'] as num?)?.toDouble() ?? 0.0,
      unitCost: _parseDecimal(json['unitCost']),
      costValueAtRisk: _parseDecimal(json['costValueAtRisk']),
      status: json['status']?.toString() ?? 'Active',
      alertLevel: json['alertLevel']?.toString() ?? 'Safe',
      clearanceDiscountPercent: rawClearance != null ? _parseDecimal(rawClearance) : null,
      clearanceBundleTag: json['clearanceBundleTag']?.toString(),
      supplierId: json['supplierId']?.toString(),
      supplierName: json['supplierName']?.toString(),
    );
  }
}

class ExpiryRadarSummaryModel {
  final int expiringWarningCount;
  final int criticalCount;
  final int expiredCount;
  final int quarantinedCount;
  final Decimal warningValueAtRisk;
  final Decimal criticalValueAtRisk;
  final Decimal expiredLossValue;
  final Decimal totalValueAtRisk;
  final String generatedAtUtc;

  ExpiryRadarSummaryModel({
    required this.expiringWarningCount,
    required this.criticalCount,
    required this.expiredCount,
    required this.quarantinedCount,
    required this.warningValueAtRisk,
    required this.criticalValueAtRisk,
    required this.expiredLossValue,
    required this.totalValueAtRisk,
    required this.generatedAtUtc,
  });

  factory ExpiryRadarSummaryModel.fromJson(Map<String, dynamic> json) {
    return ExpiryRadarSummaryModel(
      expiringWarningCount: (json['expiringWarningCount'] as num?)?.toInt() ?? 0,
      criticalCount: (json['criticalCount'] as num?)?.toInt() ?? 0,
      expiredCount: (json['expiredCount'] as num?)?.toInt() ?? 0,
      quarantinedCount: (json['quarantinedCount'] as num?)?.toInt() ?? 0,
      warningValueAtRisk: _parseDecimal(json['warningValueAtRisk']),
      criticalValueAtRisk: _parseDecimal(json['criticalValueAtRisk']),
      expiredLossValue: _parseDecimal(json['expiredLossValue']),
      totalValueAtRisk: _parseDecimal(json['totalValueAtRisk']),
      generatedAtUtc: json['generatedAtUtc']?.toString() ?? '',
    );
  }
}

class CartItemModel {
  final ProductItem product;
  double quantity;
  Decimal unitPriceDecimal;
  Decimal discountDecimal;
  String? selectedBatchId;
  String? selectedBatchNumber;
  String? selectedBatchExpiryDate;
  int? selectedBatchDaysRemaining;
  Decimal? clearanceDiscountPercent;
  bool allowExpiredSaleOverride;

  double get unitPrice => unitPriceDecimal.toDouble();
  set unitPrice(double value) => unitPriceDecimal = Decimal.parse(value.toString());
  double get discount => discountDecimal.toDouble();

  CartItemModel({
    required this.product,
    this.quantity = 1.0,
    Decimal? unitPriceDecimal,
    Decimal? discountDecimal,
    double? unitPrice,
    double discount = 0.0,
    this.selectedBatchId,
    this.selectedBatchNumber,
    this.selectedBatchExpiryDate,
    this.selectedBatchDaysRemaining,
    this.clearanceDiscountPercent,
    this.allowExpiredSaleOverride = false,
  })  : unitPriceDecimal = unitPriceDecimal ?? Decimal.parse((unitPrice ?? product.sellingPrice).toString()),
        discountDecimal = discountDecimal ?? Decimal.parse(discount.toString());

  Decimal get totalPriceDecimal {
    final qtyDec = Decimal.parse(quantity.toString());
    Decimal netUnit = unitPriceDecimal - discountDecimal;
    if (clearanceDiscountPercent != null && clearanceDiscountPercent! > Decimal.zero && discountDecimal == Decimal.zero) {
      final factor = Decimal.one - (clearanceDiscountPercent! / Decimal.fromInt(100)).toDecimal(scaleOnInfinitePrecision: 4);
      netUnit = unitPriceDecimal * factor;
    }
    if (netUnit < Decimal.zero) netUnit = Decimal.zero;
    return qtyDec * netUnit;
  }

  double get totalPrice => totalPriceDecimal.toDouble();
}

class ParkedInvoice {
  final String id;
  final String label;
  final DateTime parkedAt;
  final List<CartItemModel> items;

  ParkedInvoice({
    required this.id,
    required this.label,
    required this.parkedAt,
    required this.items,
  });
}
