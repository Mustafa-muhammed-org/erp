import 'package:decimal/decimal.dart';
import 'package:dio/dio.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:uuid/uuid.dart';
import '../models/pos_models.dart';
import '../models/expense_profit_models.dart';
import '../models/repair_models.dart';

class BatchApiException implements Exception {
  final String errorCode;
  final String domain;
  final int? statusCode;

  BatchApiException(this.errorCode, [this.domain = 'INVENTORY', this.statusCode]);

  @override
  String toString() => errorCode;
}

class ApiClient {
  static final ApiClient _instance = ApiClient._internal();
  factory ApiClient() => _instance;

  late final Dio dio;
  String baseUrl = 'http://localhost:5000';

  ApiClient._internal() {
    dio = Dio(BaseOptions(
      baseUrl: baseUrl,
      connectTimeout: const Duration(seconds: 6),
      receiveTimeout: const Duration(seconds: 6),
      headers: {
        'Content-Type': 'application/json',
        'Accept': 'application/json',
      },
    ));

    dio.interceptors.add(InterceptorsWrapper(
      onRequest: (options, handler) async {
        final prefs = await SharedPreferences.getInstance();
        final token = prefs.getString('auth_token');
        if (token != null && token.isNotEmpty) {
          options.headers['Authorization'] = 'Bearer $token';
        }
        final savedUrl = prefs.getString('api_base_url');
        if (savedUrl != null && savedUrl.isNotEmpty) {
          options.baseUrl = savedUrl;
        }
        options.headers['X-Idempotency-Key'] = const Uuid().v4();
        return handler.next(options);
      },
    ));
  }

  Future<void> updateBaseUrl(String newUrl) async {
    baseUrl = newUrl.endsWith('/') ? newUrl.substring(0, newUrl.length - 1) : newUrl;
    dio.options.baseUrl = baseUrl;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString('api_base_url', baseUrl);
  }

  Future<bool> checkHealth() async {
    try {
      final response = await dio.get('/health');
      return response.statusCode == 200;
    } on DioException {
      return false;
    }
  }

  Future<List<ProductItem>> getProducts({String? search}) async {
    final response = await dio.get('/api/pos/products', queryParameters: {
      if (search != null && search.trim().isNotEmpty) 'search': search.trim(),
    });
    if (response.statusCode == 200 && response.data is List) {
      return (response.data as List)
          .map((x) => ProductItem.fromJson(Map<String, dynamic>.from(x as Map)))
          .toList();
    }
    throw BatchApiException('ERR_PRODUCTS_FETCH_FAILED', 'POS', response.statusCode);
  }

  Future<Map<String, dynamic>> checkoutSale(Map<String, dynamic> saleData) async {
    try {
      final response = await dio.post('/api/pos/invoices', data: saleData);
      if (response.statusCode == 200 || response.statusCode == 201) {
        return {'success': true, 'data': response.data};
      }
      return {'success': false, 'errorCode': 'ERR_CHECKOUT_FAILED'};
    } on DioException catch (e) {
      final body = e.response?.data;
      final code = body is Map
          ? (body['errorCode']?.toString() ?? 'ERR_CHECKOUT_FAILED')
          : 'ERR_NETWORK';
      final domain = body is Map ? (body['domain']?.toString() ?? 'POS') : 'COMMON';
      return {
        'success': false,
        'errorCode': code,
        'domain': domain,
        'message': body is Map ? body['message']?.toString() : null,
      };
    }
  }

  Future<List<InventoryBatchModel>> getInventoryBatches({
    String? warehouseId,
    String? alertLevel,
    String? status,
    String? search,
    bool includeDepleted = false,
  }) async {
    try {
      final response = await dio.get('/api/inventory/batches', queryParameters: {
        if (warehouseId != null && warehouseId.isNotEmpty) 'warehouseId': warehouseId,
        if (alertLevel != null && alertLevel != 'ALL') 'alertLevel': alertLevel,
        if (status != null && status != 'ALL') 'status': status,
        if (search != null && search.trim().isNotEmpty) 'search': search.trim(),
        if (includeDepleted) 'includeDepleted': true,
      });
      final envelope = response.data as Map<String, dynamic>?;
      final list = envelope?['data'] as List?;
      if (list == null) return [];
      return list
          .map((item) => InventoryBatchModel.fromJson(Map<String, dynamic>.from(item as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<InventoryBatchModel>> getPosProductBatches(
    String productId,
    String warehouseId,
  ) async {
    try {
      final response = await dio.get(
        '/api/inventory/batches/pos-product/$productId',
        queryParameters: {'warehouseId': warehouseId},
      );
      final envelope = response.data as Map<String, dynamic>?;
      final list = envelope?['data'] as List?;
      if (list == null) return [];
      return list
          .map((item) => InventoryBatchModel.fromJson(Map<String, dynamic>.from(item as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<InventoryBatchModel> lookupBatch(String warehouseId, String code) async {
    try {
      final response = await dio.get(
        '/api/inventory/batches/lookup',
        queryParameters: {'warehouseId': warehouseId, 'code': code},
      );
      final envelope = response.data as Map<String, dynamic>;
      return InventoryBatchModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<ExpiryRadarSummaryModel> getExpiryRadarSummary({
    String? warehouseId,
    bool refresh = false,
  }) async {
    try {
      final response = await dio.get('/api/inventory/batches/radar-summary', queryParameters: {
        if (warehouseId != null && warehouseId.isNotEmpty) 'warehouseId': warehouseId,
        if (refresh) 'refresh': true,
      });
      final envelope = response.data as Map<String, dynamic>;
      return ExpiryRadarSummaryModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<void> triggerExpiryScan() async {
    try {
      await dio.post('/api/inventory/batches/scan');
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<InventoryBatchModel> disposeExpiredBatch(
    String batchId, {
    required String reason,
    String? notes,
  }) async {
    try {
      final response = await dio.post('/api/inventory/batches/$batchId/dispose', data: {
        'reason': reason,
        if (notes != null && notes.isNotEmpty) 'notes': notes,
      });
      final envelope = response.data as Map<String, dynamic>;
      return InventoryBatchModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<InventoryBatchModel> createClearancePromo(
    String batchId, {
    required Decimal discountPercent,
    String? bundleTag,
  }) async {
    try {
      final response = await dio.post('/api/inventory/batches/$batchId/clearance-promo', data: {
        'discountPercent': discountPercent.toDouble(),
        if (bundleTag != null && bundleTag.isNotEmpty) 'bundleTag': bundleTag,
      });
      final envelope = response.data as Map<String, dynamic>;
      return InventoryBatchModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  BatchApiException _extractBatchException(DioException e) {
    final data = e.response?.data;
    if (data is Map) {
      return BatchApiException(
        data['errorCode']?.toString() ?? 'ERR_UNKNOWN',
        data['domain']?.toString() ?? 'INVENTORY',
        e.response?.statusCode,
      );
    }
    return BatchApiException('ERR_NETWORK', 'COMMON', e.response?.statusCode);
  }

  Future<List<ExpenseCategoryModel>> getExpenseCategories() async {
    try {
      final response = await dio.get('/api/expenses/categories');
      final envelope = response.data as Map<String, dynamic>;
      final list = envelope['data'] as List? ?? const [];
      return list
          .map((e) => ExpenseCategoryModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<ExpenseCategoryModel>> seedDefaultExpenseCategories(String locale) async {
    try {
      final response = await dio.post(
        '/api/expenses/categories/seed-defaults',
        queryParameters: {'locale': locale},
      );
      final envelope = response.data as Map<String, dynamic>;
      final list = envelope['data'] as List? ?? const [];
      return list
          .map((e) => ExpenseCategoryModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<ExpenseVoucherModel>> getExpenseVouchers({
    String? groupType,
    String? branchId,
  }) async {
    try {
      final response = await dio.get('/api/expenses/vouchers', queryParameters: {
        if (groupType != null && groupType.isNotEmpty) 'groupType': groupType,
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
      });
      final envelope = response.data as Map<String, dynamic>;
      final list = envelope['data'] as List? ?? const [];
      return list
          .map((e) => ExpenseVoucherModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<ExpenseVoucherModel> createExpenseVoucher({
    String? categoryId,
    required Decimal amount,
    required String paymentSource,
    String? shiftId,
    String? beneficiaryName,
    String? notes,
    bool autoApprove = true,
  }) async {
    try {
      final response = await dio.post('/api/expenses/vouchers', data: {
        'expenseCategoryId': categoryId,
        'amount': double.parse(amount.toString()),
        'currency': 'IQD',
        'exchangeRate': 1,
        'paymentMethod': paymentSource == 'BankAccount' ? 'BANK_TRANSFER' : 'CASH',
        'paymentSource': paymentSource,
        if (shiftId != null && shiftId.isNotEmpty) 'shiftId': shiftId,
        if (beneficiaryName != null && beneficiaryName.isNotEmpty) 'beneficiaryName': beneficiaryName,
        if (notes != null && notes.isNotEmpty) 'notes': notes,
        'autoApprove': autoApprove,
      });
      final envelope = response.data as Map<String, dynamic>;
      return ExpenseVoucherModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<ExpenseVoucherModel> approveExpenseVoucher(String id) async {
    try {
      final response = await dio.post('/api/expenses/vouchers/$id/approve', data: {});
      final envelope = response.data as Map<String, dynamic>;
      return ExpenseVoucherModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<ExpenseVoucherModel> reverseExpenseVoucher(String id, String reason) async {
    try {
      final response = await dio.post('/api/expenses/vouchers/$id/reverse', data: {'reason': reason});
      final envelope = response.data as Map<String, dynamic>;
      return ExpenseVoucherModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<ExpenseBudgetStatusModel>> getExpenseBudgets({String? branchId}) async {
    try {
      final response = await dio.get('/api/expenses/budgets', queryParameters: {
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
      });
      final envelope = response.data as Map<String, dynamic>;
      final list = envelope['data'] as List? ?? const [];
      return list
          .map((e) => ExpenseBudgetStatusModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<ProfitabilityReportModel> getProfitabilityReport({String? branchId}) async {
    try {
      final response = await dio.get('/api/finance/profitability', queryParameters: {
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
      });
      final envelope = response.data as Map<String, dynamic>;
      return ProfitabilityReportModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<ProfitabilityInsightModel>> getProfitabilityInsights({String? branchId}) async {
    try {
      final response = await dio.get('/api/finance/profitability/insights', queryParameters: {
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
      });
      final envelope = response.data as Map<String, dynamic>;
      final data = Map<String, dynamic>.from(envelope['data'] as Map);
      final list = data['insights'] as List? ?? const [];
      return list
          .map((e) => ProfitabilityInsightModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<RecurringExpenseModel>> getRecurringExpenses() async {
    try {
      final response = await dio.get('/api/expenses/recurring');
      final envelope = response.data as Map<String, dynamic>;
      final list = envelope['data'] as List? ?? const [];
      return list
          .map((e) => RecurringExpenseModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RecurringExpenseModel> confirmRecurringExpense(
    String id, {
    Decimal? actualAmount,
    String? paymentSource,
    String? shiftId,
    String? notes,
  }) async {
    try {
      final response = await dio.post('/api/expenses/recurring/$id/confirm', data: {
        if (actualAmount != null) 'actualAmount': double.parse(actualAmount.toString()),
        if (paymentSource != null && paymentSource.isNotEmpty) 'paymentSource': paymentSource,
        if (shiftId != null && shiftId.isNotEmpty) 'shiftId': shiftId,
        if (notes != null && notes.isNotEmpty) 'notes': notes,
      });
      final envelope = response.data as Map<String, dynamic>;
      final data = Map<String, dynamic>.from(envelope['data'] as Map);
      return RecurringExpenseModel.fromJson(Map<String, dynamic>.from(data['rule'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<List<RepairTicketModel>> getRepairTickets({
    String? status,
    String? branchId,
    String? search,
  }) async {
    try {
      final response = await dio.get('/api/repairs/tickets', queryParameters: {
        if (status != null && status.isNotEmpty && status != 'ALL') 'status': status,
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
        if (search != null && search.trim().isNotEmpty) 'search': search.trim(),
        'page': 1,
        'pageSize': 50,
      });
      final envelope = response.data as Map<String, dynamic>;
      final data = Map<String, dynamic>.from(envelope['data'] as Map);
      final list = data['items'] as List? ?? const [];
      return list
          .map((e) => RepairTicketModel.fromJson(Map<String, dynamic>.from(e as Map)))
          .toList();
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairWorkshopSummaryModel> getRepairSummary({String? branchId}) async {
    try {
      final response = await dio.get('/api/repairs/summary', queryParameters: {
        if (branchId != null && branchId.isNotEmpty) 'branchId': branchId,
      });
      final envelope = response.data as Map<String, dynamic>;
      return RepairWorkshopSummaryModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairTicketModel> createRepairTicket({
    required String customerName,
    String? customerPhone,
    required String deviceName,
    String? deviceModel,
    String? serialNumber,
    required String issueDescription,
    String? technicianName,
    required Decimal estimatedCost,
    required Decimal laborFee,
  }) async {
    try {
      final response = await dio.post('/api/repairs/tickets', data: {
        'customerName': customerName.trim(),
        if (customerPhone != null && customerPhone.trim().isNotEmpty) 'customerPhone': customerPhone.trim(),
        'deviceName': deviceName.trim(),
        if (deviceModel != null && deviceModel.trim().isNotEmpty) 'deviceModel': deviceModel.trim(),
        if (serialNumber != null && serialNumber.trim().isNotEmpty) 'serialNumber': serialNumber.trim(),
        'issueDescription': issueDescription.trim(),
        if (technicianName != null && technicianName.trim().isNotEmpty) 'technicianName': technicianName.trim(),
        'estimatedCost': num.parse(estimatedCost.toString()),
        'laborFee': num.parse(laborFee.toString()),
      });
      final envelope = response.data as Map<String, dynamic>;
      return RepairTicketModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairTicketModel> updateRepairStatus(String id, String status) async {
    try {
      final response = await dio.post('/api/repairs/tickets/$id/status', data: {'status': status});
      final envelope = response.data as Map<String, dynamic>;
      return RepairTicketModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairTicketModel> reverseRepairPart(String ticketId, String partId, String reason) async {
    try {
      final response = await dio.post('/api/repairs/tickets/$ticketId/parts/$partId/reverse', data: {'reason': reason});
      final envelope = response.data as Map<String, dynamic>;
      return RepairTicketModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairTicketModel> deliverRepairTicket(
    String id, {
    required String paymentMethod,
    String? shiftId,
  }) async {
    try {
      final response = await dio.post('/api/repairs/tickets/$id/deliver', data: {
        'paymentMethod': paymentMethod,
        if (shiftId != null && shiftId.trim().isNotEmpty) 'shiftId': shiftId.trim(),
      });
      final envelope = response.data as Map<String, dynamic>;
      return RepairTicketModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }

  Future<RepairTicketModel> cancelRepairTicket(String id, String reason) async {
    try {
      final response = await dio.post('/api/repairs/tickets/$id/cancel', data: {'reason': reason});
      final envelope = response.data as Map<String, dynamic>;
      return RepairTicketModel.fromJson(Map<String, dynamic>.from(envelope['data'] as Map));
    } on DioException catch (e) {
      throw _extractBatchException(e);
    }
  }
}
