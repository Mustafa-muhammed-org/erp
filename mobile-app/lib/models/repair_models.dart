import 'package:decimal/decimal.dart';
import 'expense_profit_models.dart';

class RepairTicketPartModel {
  final String id;
  final String ticketId;
  final String warehouseId;
  final String warehouseName;
  final String productId;
  final String productName;
  final String productSku;
  final Decimal quantity;
  final Decimal unitCost;
  final Decimal unitPrice;
  final Decimal lineCostTotal;
  final Decimal linePriceTotal;
  final String status;

  RepairTicketPartModel({
    required this.id,
    required this.ticketId,
    required this.warehouseId,
    required this.warehouseName,
    required this.productId,
    required this.productName,
    required this.productSku,
    required this.quantity,
    required this.unitCost,
    required this.unitPrice,
    required this.lineCostTotal,
    required this.linePriceTotal,
    required this.status,
  });

  factory RepairTicketPartModel.fromJson(Map<String, dynamic> json) {
    return RepairTicketPartModel(
      id: json['id']?.toString() ?? '',
      ticketId: json['ticketId']?.toString() ?? '',
      warehouseId: json['warehouseId']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      productId: json['productId']?.toString() ?? '',
      productName: json['productName']?.toString() ?? '',
      productSku: json['productSku']?.toString() ?? '',
      quantity: parseSafeDecimal(json['quantity']),
      unitCost: parseSafeDecimal(json['unitCost']),
      unitPrice: parseSafeDecimal(json['unitPrice']),
      lineCostTotal: parseSafeDecimal(json['lineCostTotal']),
      linePriceTotal: parseSafeDecimal(json['linePriceTotal']),
      status: json['status']?.toString() ?? 'POSTED',
    );
  }
}

class RepairTicketModel {
  final String id;
  final String branchId;
  final String branchName;
  final String ticketNumber;
  final String? customerId;
  final String customerName;
  final String? customerPhone;
  final String deviceName;
  final String? deviceModel;
  final String? serialNumber;
  final String issueDescription;
  final String? diagnosisNotes;
  final String? technicianName;
  final String status;
  final String currency;
  final Decimal estimatedCost;
  final Decimal laborFee;
  final Decimal partsTotalCharge;
  final Decimal partsTotalCost;
  final Decimal discountAmount;
  final Decimal totalAmount;
  final String paymentStatus;
  final String? paymentMethod;
  final List<RepairTicketPartModel> parts;

  RepairTicketModel({
    required this.id,
    required this.branchId,
    required this.branchName,
    required this.ticketNumber,
    this.customerId,
    required this.customerName,
    this.customerPhone,
    required this.deviceName,
    this.deviceModel,
    this.serialNumber,
    required this.issueDescription,
    this.diagnosisNotes,
    this.technicianName,
    required this.status,
    required this.currency,
    required this.estimatedCost,
    required this.laborFee,
    required this.partsTotalCharge,
    required this.partsTotalCost,
    required this.discountAmount,
    required this.totalAmount,
    required this.paymentStatus,
    this.paymentMethod,
    required this.parts,
  });

  factory RepairTicketModel.fromJson(Map<String, dynamic> json) {
    final rawParts = json['parts'] as List? ?? const [];
    return RepairTicketModel(
      id: json['id']?.toString() ?? '',
      branchId: json['branchId']?.toString() ?? '',
      branchName: json['branchName']?.toString() ?? '',
      ticketNumber: json['ticketNumber']?.toString() ?? '',
      customerId: json['customerId']?.toString(),
      customerName: json['customerName']?.toString() ?? '',
      customerPhone: json['customerPhone']?.toString(),
      deviceName: json['deviceName']?.toString() ?? '',
      deviceModel: json['deviceModel']?.toString(),
      serialNumber: json['serialNumber']?.toString(),
      issueDescription: json['issueDescription']?.toString() ?? '',
      diagnosisNotes: json['diagnosisNotes']?.toString(),
      technicianName: json['technicianName']?.toString(),
      status: json['status']?.toString() ?? 'Received',
      currency: json['currency']?.toString() ?? 'IQD',
      estimatedCost: parseSafeDecimal(json['estimatedCost']),
      laborFee: parseSafeDecimal(json['laborFee']),
      partsTotalCharge: parseSafeDecimal(json['partsTotalCharge']),
      partsTotalCost: parseSafeDecimal(json['partsTotalCost']),
      discountAmount: parseSafeDecimal(json['discountAmount']),
      totalAmount: parseSafeDecimal(json['totalAmount']),
      paymentStatus: json['paymentStatus']?.toString() ?? 'UNPAID',
      paymentMethod: json['paymentMethod']?.toString(),
      parts: rawParts
          .map((e) => RepairTicketPartModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList(),
    );
  }
}

class RepairWorkshopSummaryModel {
  final int openCount;
  final int readyForPickupCount;
  final Decimal totalRevenue;
  final Decimal totalPartsCost;
  final Decimal totalLaborRevenue;
  final Decimal netWorkshopMargin;

  RepairWorkshopSummaryModel({
    required this.openCount,
    required this.readyForPickupCount,
    required this.totalRevenue,
    required this.totalPartsCost,
    required this.totalLaborRevenue,
    required this.netWorkshopMargin,
  });

  factory RepairWorkshopSummaryModel.fromJson(Map<String, dynamic> json) {
    return RepairWorkshopSummaryModel(
      openCount: (json['openCount'] as num?)?.toInt() ?? 0,
      readyForPickupCount: (json['readyForPickupCount'] as num?)?.toInt() ?? 0,
      totalRevenue: parseSafeDecimal(json['totalRevenue']),
      totalPartsCost: parseSafeDecimal(json['totalPartsCost']),
      totalLaborRevenue: parseSafeDecimal(json['totalLaborRevenue']),
      netWorkshopMargin: parseSafeDecimal(json['netWorkshopMargin']),
    );
  }
}
