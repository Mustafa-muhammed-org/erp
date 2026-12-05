import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import '../l10n/batch_strings.dart';
import '../models/pos_models.dart';
import '../services/api_client.dart';

class ExpiryRadarScreen extends StatefulWidget {
  final String? warehouseId;

  const ExpiryRadarScreen({super.key, this.warehouseId});

  @override
  State<ExpiryRadarScreen> createState() => _ExpiryRadarScreenState();
}

class _ExpiryRadarScreenState extends State<ExpiryRadarScreen> {
  final ApiClient _api = ApiClient();
  final TextEditingController _searchController = TextEditingController();

  bool _loading = true;
  bool _scanning = false;
  String? _errorCode;
  String _selectedAlertFilter = 'ALL';

  ExpiryRadarSummaryModel? _summary;
  List<InventoryBatchModel> _batches = [];

  @override
  void initState() {
    super.initState();
    _loadData();
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _loadData({bool refreshSummary = false}) async {
    setState(() {
      _loading = true;
      _errorCode = null;
    });

    try {
      final results = await Future.wait([
        _api.getExpiryRadarSummary(warehouseId: widget.warehouseId, refresh: refreshSummary),
        _api.getInventoryBatches(
          warehouseId: widget.warehouseId,
          alertLevel: _selectedAlertFilter == 'Quarantined' ? null : _selectedAlertFilter,
          status: _selectedAlertFilter == 'Quarantined' ? 'Quarantined' : null,
          search: _searchController.text,
        ),
      ]);

      if (!mounted) return;
      setState(() {
        _summary = results[0] as ExpiryRadarSummaryModel;
        _batches = results[1] as List<InventoryBatchModel>;
        _loading = false;
      });
    } on BatchApiException catch (e) {
      if (!mounted) return;
      setState(() {
        _errorCode = e.errorCode;
        _loading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _errorCode = 'ERR_NETWORK';
        _loading = false;
      });
    }
  }

  Future<void> _triggerScan() async {
    setState(() => _scanning = true);
    try {
      await _api.triggerExpiryScan();
      await _loadData(refreshSummary: true);
    } on BatchApiException catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(BatchStrings.of(context).errorForCode(e.errorCode)),
          backgroundColor: Colors.red.shade800,
        ),
      );
    } finally {
      if (mounted) setState(() => _scanning = false);
    }
  }

  Future<void> _openClearanceDialog(InventoryBatchModel batch) async {
    final tr = BatchStrings.of(context);
    final pctCtrl = TextEditingController(
      text: (batch.clearanceDiscountPercent ?? Decimal.fromInt(20)).toString(),
    );
    final tagCtrl = TextEditingController(text: batch.clearanceBundleTag ?? '');

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: const Color(0xFF1E293B),
        title: Text(tr.actionPromo, style: const TextStyle(color: Colors.white, fontSize: 16)),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              '${batch.productName} · ${batch.batchNumber}',
              style: const TextStyle(color: Colors.white70, fontSize: 12),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: pctCtrl,
              keyboardType: TextInputType.number,
              style: const TextStyle(color: Colors.white),
              decoration: InputDecoration(
                labelText: tr.discountPercentLabel,
                labelStyle: const TextStyle(color: Colors.white60),
              ),
            ),
            const SizedBox(height: 8),
            TextField(
              controller: tagCtrl,
              style: const TextStyle(color: Colors.white),
              decoration: InputDecoration(
                labelText: tr.bundleTagLabel,
                labelStyle: const TextStyle(color: Colors.white60),
              ),
            ),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(tr.cancel)),
          ElevatedButton(onPressed: () => Navigator.of(ctx).pop(true), child: Text(tr.confirm)),
        ],
      ),
    );

    if (confirmed != true || !mounted) return;
    final pct = Decimal.tryParse(pctCtrl.text.trim()) ?? Decimal.fromInt(10);
    try {
      await _api.createClearancePromo(
        batch.id,
        discountPercent: pct,
        bundleTag: tagCtrl.text.trim().isEmpty ? null : tagCtrl.text.trim(),
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr.promoSuccess), backgroundColor: Colors.green.shade800),
      );
      await _loadData(refreshSummary: true);
    } on BatchApiException catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr.errorForCode(e.errorCode)), backgroundColor: Colors.red.shade800),
      );
    }
  }

  Future<void> _openDisposeDialog(InventoryBatchModel batch) async {
    final tr = BatchStrings.of(context);
    final reasonCtrl = TextEditingController(text: tr.disposeReasonDefault);

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: const Color(0xFF1E293B),
        title: Text(tr.actionDispose, style: const TextStyle(color: Colors.redAccent, fontSize: 16)),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '${batch.productName} · ${batch.batchNumber} (${batch.remainingQuantity.toStringAsFixed(0)})',
              style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 12),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: reasonCtrl,
              style: const TextStyle(color: Colors.white),
              decoration: InputDecoration(
                labelText: tr.disposeReasonLabel,
                labelStyle: const TextStyle(color: Colors.white60),
              ),
            ),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(tr.cancel)),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: Colors.red.shade700),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: Text(tr.confirm, style: const TextStyle(color: Colors.white)),
          ),
        ],
      ),
    );

    if (confirmed != true || !mounted) return;
    try {
      await _api.disposeExpiredBatch(
        batch.id,
        reason: reasonCtrl.text.trim().isEmpty ? tr.disposeReasonDefault : reasonCtrl.text.trim(),
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr.disposeSuccess), backgroundColor: Colors.green.shade800),
      );
      await _loadData(refreshSummary: true);
    } on BatchApiException catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(tr.errorForCode(e.errorCode)), backgroundColor: Colors.red.shade800),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final tr = BatchStrings.of(context);
    final summary = _summary;

    return Padding(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(Icons.event_available_outlined, color: Color(0xFF38BDF8), size: 26),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  tr.expiryRadarTitle,
                  style: const TextStyle(color: Colors.white, fontSize: 20, fontWeight: FontWeight.bold),
                ),
              ),
              ElevatedButton.icon(
                onPressed: _scanning ? null : _triggerScan,
                icon: const Icon(Icons.radar, size: 18),
                label: Text(_scanning ? tr.scanning : tr.scanBatchesNow),
              ),
            ],
          ),
          const SizedBox(height: 16),

          // KPI Cards
          Row(
            children: [
              _kpiCard(tr.kpiWarning, '${summary?.expiringWarningCount ?? 0}', Colors.amber),
              const SizedBox(width: 10),
              _kpiCard(tr.kpiCritical, '${summary?.criticalCount ?? 0}', Colors.orangeAccent),
              const SizedBox(width: 10),
              _kpiCard(tr.kpiExpired, '${summary?.expiredCount ?? 0}', Colors.redAccent),
              const SizedBox(width: 10),
              _kpiCard(
                tr.kpiValueAtRisk,
                summary != null ? summary.totalValueAtRisk.toStringAsFixed(2) : '0.00',
                const Color(0xFF38BDF8),
              ),
            ],
          ),
          const SizedBox(height: 14),

          // Filters + Search
          Row(
            children: [
              Wrap(
                spacing: 8,
                children: [
                  for (final entry in [
                    MapEntry('ALL', tr.filterAll),
                    MapEntry('Critical', tr.filterCritical),
                    MapEntry('Warning', tr.filterWarning),
                    MapEntry('Expired', tr.filterExpired),
                    MapEntry('Quarantined', tr.filterQuarantined),
                  ])
                    ChoiceChip(
                      label: Text(entry.value),
                      selected: _selectedAlertFilter == entry.key,
                      onSelected: (_) {
                        setState(() => _selectedAlertFilter = entry.key);
                        _loadData();
                      },
                    ),
                ],
              ),
              const SizedBox(width: 16),
              Expanded(
                child: TextField(
                  controller: _searchController,
                  onSubmitted: (_) => _loadData(),
                  style: const TextStyle(color: Colors.white, fontSize: 13),
                  decoration: InputDecoration(
                    hintText: tr.searchPlaceholder,
                    hintStyle: const TextStyle(color: Colors.white38),
                    prefixIcon: const Icon(Icons.search, color: Colors.white54, size: 18),
                    isDense: true,
                    filled: true,
                    fillColor: const Color(0xFF1E293B),
                    border: OutlineInputBorder(borderRadius: BorderRadius.circular(10)),
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 14),

          if (_errorCode != null)
            Container(
              width: double.infinity,
              margin: const EdgeInsets.only(bottom: 12),
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: Colors.red.withOpacity(0.15),
                border: Border.all(color: Colors.redAccent),
                borderRadius: BorderRadius.circular(10),
              ),
              child: Text(
                tr.errorForCode(_errorCode!),
                style: const TextStyle(color: Colors.redAccent, fontWeight: FontWeight.bold),
              ),
            ),

          Expanded(
            child: _loading
                ? const Center(child: CircularProgressIndicator())
                : _batches.isEmpty
                    ? Center(
                        child: Text(tr.noBatchesFound, style: const TextStyle(color: Colors.white54)),
                      )
                    : ListView.separated(
                        itemCount: _batches.length,
                        separatorBuilder: (_, __) => const SizedBox(height: 8),
                        itemBuilder: (context, idx) {
                          final b = _batches[idx];
                          final badgeColor = b.isExpired
                              ? Colors.redAccent
                              : b.alertLevel == 'Critical'
                                  ? Colors.orangeAccent
                                  : b.alertLevel == 'Warning'
                                      ? Colors.amber
                                      : Colors.greenAccent;
                          final countdown = b.daysRemaining < 0
                              ? tr.expiredDaysAgo(-b.daysRemaining)
                              : b.daysRemaining == 0
                                  ? tr.expiresToday()
                                  : tr.daysLeft(b.daysRemaining);

                          return Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: const Color(0xFF1E293B),
                              borderRadius: BorderRadius.circular(10),
                              border: Border.all(color: const Color(0xFF334155)),
                            ),
                            child: Row(
                              children: [
                                Expanded(
                                  child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        '${b.productName} · ${b.batchNumber}',
                                        style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold),
                                      ),
                                      const SizedBox(height: 4),
                                      Text(
                                        '${b.warehouseName} | EXP: ${b.expiryDate} ($countdown) | Qty: ${b.remainingQuantity.toStringAsFixed(0)}',
                                        style: const TextStyle(color: Colors.white70, fontSize: 12),
                                      ),
                                    ],
                                  ),
                                ),
                                Container(
                                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                                  decoration: BoxDecoration(
                                    color: badgeColor.withOpacity(0.15),
                                    borderRadius: BorderRadius.circular(6),
                                    border: Border.all(color: badgeColor),
                                  ),
                                  child: Text(
                                    b.isExpired ? tr.expiredBadge : b.alertLevel,
                                    style: TextStyle(color: badgeColor, fontSize: 11, fontWeight: FontWeight.bold),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                if (!b.isExpired && !b.isQuarantined)
                                  TextButton.icon(
                                    onPressed: () => _openClearanceDialog(b),
                                    icon: const Icon(Icons.local_offer_outlined, size: 16),
                                    label: Text(tr.actionPromo),
                                  ),
                                if (b.remainingQuantity > 0)
                                  TextButton.icon(
                                    onPressed: () => _openDisposeDialog(b),
                                    icon: const Icon(Icons.delete_forever_outlined, color: Colors.redAccent, size: 16),
                                    label: Text(tr.actionDispose, style: const TextStyle(color: Colors.redAccent)),
                                  ),
                              ],
                            ),
                          );
                        },
                      ),
          ),
        ],
      ),
    );
  }

  Widget _kpiCard(String title, String value, Color accent) {
    return Expanded(
      child: Container(
        padding: const EdgeInsets.all(14),
        decoration: BoxDecoration(
          color: const Color(0xFF1E293B),
          borderRadius: BorderRadius.circular(12),
          border: Border.all(color: accent.withOpacity(0.35)),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(title, style: const TextStyle(color: Colors.white70, fontSize: 12)),
            const SizedBox(height: 6),
            Text(value, style: TextStyle(color: accent, fontSize: 20, fontWeight: FontWeight.w900)),
          ],
        ),
      ),
    );
  }
}
