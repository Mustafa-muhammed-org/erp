import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import '../l10n/repair_strings.dart';
import '../models/repair_models.dart';
import '../services/api_client.dart';

class RepairWorkshopScreen extends StatefulWidget {
  const RepairWorkshopScreen({super.key});

  @override
  State<RepairWorkshopScreen> createState() => _RepairWorkshopScreenState();
}

class _RepairWorkshopScreenState extends State<RepairWorkshopScreen> {
  final ApiClient _api = ApiClient();

  bool _isLoading = true;
  bool _isSaving = false;
  String? _errorCode;
  String _statusFilter = 'ALL';
  List<RepairTicketModel> _tickets = [];
  RepairWorkshopSummaryModel? _summary;
  String? _selectedId;

  static const _filters = [
    'ALL',
    'Received',
    'InProgress',
    'AwaitingApproval',
    'ReadyForPickup',
    'Delivered',
    'Cancelled',
  ];

  @override
  void initState() {
    super.initState();
    _loadData();
  }

  Future<void> _loadData() async {
    setState(() {
      _isLoading = true;
      _errorCode = null;
    });
    try {
      final results = await Future.wait([
        _api.getRepairTickets(status: _statusFilter),
        _api.getRepairSummary(),
      ]);
      if (!mounted) return;
      final loaded = results[0] as List<RepairTicketModel>;
      setState(() {
        _tickets = loaded;
        _summary = results[1] as RepairWorkshopSummaryModel;
        _selectedId = _selectedId != null && loaded.any((t) => t.id == _selectedId)
            ? _selectedId
            : (loaded.isNotEmpty ? loaded.first.id : null);
        _isLoading = false;
      });
    } on BatchApiException catch (ex) {
      if (!mounted) return;
      setState(() {
        _errorCode = ex.errorCode;
        _isLoading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _errorCode = 'ERR_NETWORK';
        _isLoading = false;
      });
    }
  }

  RepairTicketModel? get _selectedTicket {
    if (_selectedId == null) return null;
    for (final t in _tickets) {
      if (t.id == _selectedId) return t;
    }
    return null;
  }

  Future<void> _openCreateDialog() async {
    final s = RepairStrings.of(context);
    final customerCtrl = TextEditingController();
    final phoneCtrl = TextEditingController();
    final deviceCtrl = TextEditingController();
    final modelCtrl = TextEditingController();
    final serialCtrl = TextEditingController();
    final issueCtrl = TextEditingController();
    final techCtrl = TextEditingController();
    final laborCtrl = TextEditingController(text: '0');

    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(s.newTicketBtn),
        content: SingleChildScrollView(
          child: SizedBox(
            width: 420,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                TextField(controller: customerCtrl, decoration: InputDecoration(labelText: s.customerNameLabel)),
                TextField(controller: phoneCtrl, decoration: InputDecoration(labelText: s.customerPhoneLabel)),
                TextField(controller: deviceCtrl, decoration: InputDecoration(labelText: s.deviceNameLabel)),
                TextField(controller: modelCtrl, decoration: InputDecoration(labelText: s.deviceModelLabel)),
                TextField(controller: serialCtrl, decoration: InputDecoration(labelText: s.serialNumberLabel)),
                TextField(controller: techCtrl, decoration: InputDecoration(labelText: s.technicianLabel)),
                TextField(controller: laborCtrl, keyboardType: TextInputType.number, decoration: InputDecoration(labelText: s.laborFeeLabel)),
                TextField(controller: issueCtrl, maxLines: 2, decoration: InputDecoration(labelText: s.issueLabel)),
              ],
            ),
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(), child: Text(s.cancelBtn)),
          ElevatedButton(
            onPressed: _isSaving
                ? null
                : () async {
                    if (customerCtrl.text.trim().isEmpty || deviceCtrl.text.trim().isEmpty || issueCtrl.text.trim().isEmpty) {
                      return;
                    }
                    setState(() => _isSaving = true);
                    try {
                      final created = await _api.createRepairTicket(
                        customerName: customerCtrl.text,
                        customerPhone: phoneCtrl.text,
                        deviceName: deviceCtrl.text,
                        deviceModel: modelCtrl.text,
                        serialNumber: serialCtrl.text,
                        issueDescription: issueCtrl.text,
                        technicianName: techCtrl.text,
                        estimatedCost: Decimal.zero,
                        laborFee: Decimal.tryParse(laborCtrl.text.trim()) ?? Decimal.zero,
                      );
                      if (ctx.mounted) Navigator.of(ctx).pop();
                      if (!mounted) return;
                      setState(() {
                        _tickets = [created, ..._tickets];
                        _selectedId = created.id;
                      });
                      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.createSuccess)));
                      await _loadData();
                    } on BatchApiException catch (ex) {
                      if (mounted) {
                        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.errorForCode(ex.errorCode))));
                      }
                    } finally {
                      if (mounted) setState(() => _isSaving = false);
                    }
                  },
            child: Text(s.saveBtn),
          ),
        ],
      ),
    );
  }

  Future<void> _changeStatus(RepairTicketModel ticket, String status) async {
    if (_isSaving) return;
    final s = RepairStrings.of(context);
    setState(() => _isSaving = true);
    try {
      final updated = await _api.updateRepairStatus(ticket.id, status);
      if (!mounted) return;
      setState(() {
        _tickets = _tickets.map((t) => t.id == updated.id ? updated : t).toList();
      });
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.statusSuccess)));
    } on BatchApiException catch (ex) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.errorForCode(ex.errorCode))));
      }
    } finally {
      if (mounted) setState(() => _isSaving = false);
    }
  }

  Future<void> _openDeliverDialog(RepairTicketModel ticket) async {
    final s = RepairStrings.of(context);
    String method = 'CASH';
    final shiftCtrl = TextEditingController();

    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModalState) => AlertDialog(
          title: Text(s.deliverAndPayBtn),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              DropdownButtonFormField<String>(
                value: method,
                decoration: InputDecoration(labelText: s.paymentMethodLabel),
                items: const [
                  DropdownMenuItem(value: 'CASH', child: Text('CASH')),
                  DropdownMenuItem(value: 'CARD', child: Text('CARD')),
                  DropdownMenuItem(value: 'BANK_TRANSFER', child: Text('BANK_TRANSFER')),
                  DropdownMenuItem(value: 'ZAIN_CASH', child: Text('ZAIN_CASH')),
                  DropdownMenuItem(value: 'QI_CARD', child: Text('QI_CARD')),
                ],
                onChanged: (v) {
                  if (v != null) setModalState(() => method = v);
                },
              ),
              TextField(controller: shiftCtrl, decoration: InputDecoration(labelText: s.shiftIdLabel)),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.of(ctx).pop(), child: Text(s.cancelBtn)),
            ElevatedButton(
              onPressed: _isSaving
                  ? null
                  : () async {
                      setState(() => _isSaving = true);
                      try {
                        final updated = await _api.deliverRepairTicket(
                          ticket.id,
                          paymentMethod: method,
                          shiftId: shiftCtrl.text,
                        );
                        if (ctx.mounted) Navigator.of(ctx).pop();
                        if (!mounted) return;
                        setState(() {
                          _tickets = _tickets.map((t) => t.id == updated.id ? updated : t).toList();
                        });
                        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.deliveredSuccess)));
                        await _loadData();
                      } on BatchApiException catch (ex) {
                        if (mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.errorForCode(ex.errorCode))));
                        }
                      } finally {
                        if (mounted) setState(() => _isSaving = false);
                      }
                    },
              child: Text(s.saveBtn),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _openReasonAction({
    required String title,
    required Future<void> Function(String reason) onSubmit,
  }) async {
    final s = RepairStrings.of(context);
    final reasonCtrl = TextEditingController();
    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModalState) {
          final isValid = reasonCtrl.text.trim().length >= 3;
          return AlertDialog(
            title: Text(title),
            content: TextField(
              controller: reasonCtrl,
              maxLines: 2,
              onChanged: (_) => setModalState(() {}),
              decoration: InputDecoration(labelText: s.reasonLabel),
            ),
            actions: [
              TextButton(onPressed: () => Navigator.of(ctx).pop(), child: Text(s.cancelBtn)),
              ElevatedButton(
                onPressed: _isSaving || !isValid
                    ? null
                    : () async {
                        Navigator.of(ctx).pop();
                        await onSubmit(reasonCtrl.text.trim());
                      },
                child: Text(s.saveBtn),
              ),
            ],
          );
        },
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final s = RepairStrings.of(context);
    final selected = _selectedTicket;

    return Scaffold(
      backgroundColor: Colors.transparent,
      body: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                const Icon(Icons.build_circle_outlined, color: Color(0xFF6000FF), size: 28),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    s.screenTitle,
                    style: const TextStyle(fontSize: 20, fontWeight: FontWeight.bold, color: Colors.white),
                  ),
                ),
                OutlinedButton.icon(
                  onPressed: _isLoading ? null : _loadData,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: Text(s.refreshBtn),
                ),
                const SizedBox(width: 8),
                ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(backgroundColor: const Color(0xFF6000FF)),
                  onPressed: _openCreateDialog,
                  icon: const Icon(Icons.add, size: 16, color: Colors.white),
                  label: Text(s.newTicketBtn, style: const TextStyle(color: Colors.white)),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (_summary != null)
              Wrap(
                spacing: 10,
                runSpacing: 10,
                children: [
                  _kpiChip(s.openTicketsKpi, _summary!.openCount.toString()),
                  _kpiChip(s.readyPickupKpi, _summary!.readyForPickupCount.toString()),
                  _kpiChip(s.revenueKpi, _summary!.totalRevenue.toStringAsFixed(0)),
                  _kpiChip(s.partsCostKpi, _summary!.totalPartsCost.toStringAsFixed(0)),
                  _kpiChip(s.netMarginKpi, _summary!.netWorkshopMargin.toStringAsFixed(0)),
                ],
              ),
            const SizedBox(height: 12),
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: _filters.map((f) {
                  final active = _statusFilter == f;
                  return Padding(
                    padding: const EdgeInsetsDirectional.only(end: 8),
                    child: ChoiceChip(
                      label: Text(s.statusLabel(f)),
                      selected: active,
                      onSelected: (_) {
                        setState(() => _statusFilter = f);
                        _loadData();
                      },
                    ),
                  );
                }).toList(),
              ),
            ),
            const SizedBox(height: 12),
            if (_errorCode != null)
              Container(
                padding: const EdgeInsets.all(12),
                margin: const EdgeInsets.only(bottom: 12),
                decoration: BoxDecoration(
                  color: Colors.redAccent.withOpacity(0.12),
                  border: Border.all(color: Colors.redAccent),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Row(
                  children: [
                    const Icon(Icons.error_outline, color: Colors.redAccent),
                    const SizedBox(width: 8),
                    Expanded(child: Text(s.errorForCode(_errorCode!), style: const TextStyle(color: Colors.redAccent))),
                    TextButton(onPressed: _loadData, child: Text(s.retryBtn)),
                  ],
                ),
              ),
            Expanded(
              child: _isLoading
                  ? const Center(child: CircularProgressIndicator())
                  : _tickets.isEmpty
                      ? Center(child: Text(s.emptyTickets, style: const TextStyle(color: Colors.white60)))
                      : Row(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Expanded(
                              flex: 2,
                              child: ListView.separated(
                                itemCount: _tickets.length,
                                separatorBuilder: (_, __) => const SizedBox(height: 8),
                                itemBuilder: (_, i) {
                                  final t = _tickets[i];
                                  final isSel = t.id == _selectedId;
                                  return ListTile(
                                    selected: isSel,
                                    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
                                    tileColor: isSel ? const Color(0xFF6000FF).withOpacity(0.18) : const Color(0xFF1E293B),
                                    title: Text('${t.ticketNumber} · ${t.deviceName}', style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 13)),
                                    subtitle: Text('${t.customerName} · ${s.statusLabel(t.status)}', style: const TextStyle(color: Colors.white70, fontSize: 12)),
                                    trailing: Text('${t.totalAmount.toStringAsFixed(0)} ${t.currency}', style: const TextStyle(color: Color(0xFF38BDF8), fontWeight: FontWeight.bold)),
                                    onTap: () => setState(() => _selectedId = t.id),
                                  );
                                },
                              ),
                            ),
                            const SizedBox(width: 14),
                            Expanded(
                              flex: 3,
                              child: selected == null
                                  ? Center(child: Text(s.selectTicketHint, style: const TextStyle(color: Colors.white54)))
                                  : Container(
                                      padding: const EdgeInsets.all(16),
                                      decoration: BoxDecoration(
                                        color: const Color(0xFF1E293B),
                                        borderRadius: BorderRadius.circular(16),
                                      ),
                                      child: SingleChildScrollView(
                                        child: Column(
                                          crossAxisAlignment: CrossAxisAlignment.start,
                                          children: [
                                            Row(
                                              children: [
                                                Expanded(
                                                  child: Text(
                                                    '${selected.ticketNumber} · ${selected.deviceName}',
                                                    style: const TextStyle(color: Colors.white, fontSize: 16, fontWeight: FontWeight.bold),
                                                  ),
                                                ),
                                                if (selected.status != 'Delivered' && selected.status != 'Cancelled') ...[
                                                  OutlinedButton(
                                                    onPressed: () => _openReasonAction(
                                                      title: s.cancelTicketBtn,
                                                      onSubmit: (reason) async {
                                                        await _api.cancelRepairTicket(selected.id, reason);
                                                        if (mounted) {
                                                          ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.cancelledSuccess)));
                                                          await _loadData();
                                                        }
                                                      },
                                                    ),
                                                    child: Text(s.cancelTicketBtn),
                                                  ),
                                                  const SizedBox(width: 8),
                                                  ElevatedButton(
                                                    onPressed: () => _openDeliverDialog(selected),
                                                    child: Text(s.deliverAndPayBtn),
                                                  ),
                                                ],
                                              ],
                                            ),
                                            const SizedBox(height: 8),
                                            Text('${s.customerNameLabel}: ${selected.customerName}', style: const TextStyle(color: Colors.white70)),
                                            const SizedBox(height: 4),
                                            Text('${s.issueLabel}: ${selected.issueDescription}', style: const TextStyle(color: Colors.white70)),
                                            const SizedBox(height: 10),
                                            if (selected.status != 'Delivered' && selected.status != 'Cancelled')
                                              Wrap(
                                                spacing: 8,
                                                children: ['InProgress', 'AwaitingApproval', 'ReadyForPickup']
                                                    .map((st) => ActionChip(
                                                          label: Text(s.statusLabel(st)),
                                                          onPressed: selected.status == st ? null : () => _changeStatus(selected, st),
                                                        ))
                                                    .toList(),
                                              ),
                                            const Divider(height: 24, color: Colors.white24),
                                            Row(
                                              mainAxisAlignment: MainAxisAlignment.spaceBetween,
                                              children: [
                                                Text('${s.partsChargeLabel}: ${selected.partsTotalCharge.toStringAsFixed(0)} ${selected.currency}', style: const TextStyle(color: Colors.white70)),
                                                Text('${s.laborFeeLabel}: ${selected.laborFee.toStringAsFixed(0)} ${selected.currency}', style: const TextStyle(color: Colors.white70)),
                                                Text('${s.totalDueLabel}: ${selected.totalAmount.toStringAsFixed(0)} ${selected.currency}', style: const TextStyle(color: Color(0xFF38BDF8), fontWeight: FontWeight.bold)),
                                              ],
                                            ),
                                            const SizedBox(height: 16),
                                            Text(s.sparePartsTitle, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold)),
                                            const SizedBox(height: 8),
                                            ...selected.parts.map((part) => ListTile(
                                                  dense: true,
                                                  title: Text('${part.productName} (${part.productSku})', style: const TextStyle(color: Colors.white)),
                                                  subtitle: Text('${part.warehouseName} · x${part.quantity} · ${part.status}', style: const TextStyle(color: Colors.white60)),
                                                  trailing: part.status == 'POSTED' && selected.status != 'Delivered' && selected.status != 'Cancelled'
                                                      ? TextButton(
                                                          onPressed: () => _openReasonAction(
                                                            title: s.reversePartBtn,
                                                            onSubmit: (reason) async {
                                                              await _api.reverseRepairPart(selected.id, part.id, reason);
                                                              if (mounted) {
                                                                ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.partReversedSuccess)));
                                                                await _loadData();
                                                              }
                                                            },
                                                          ),
                                                          child: Text(s.reversePartBtn),
                                                        )
                                                      : Text('${part.linePriceTotal.toStringAsFixed(0)} ${selected.currency}', style: const TextStyle(color: Colors.white70)),
                                                )),
                                          ],
                                        ),
                                      ),
                                    ),
                            ),
                          ],
                        ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _kpiChip(String label, String value) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: const Color(0xFF1E293B),
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: Colors.white12),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(label, style: const TextStyle(color: Colors.white60, fontSize: 11)),
          const SizedBox(height: 4),
          Text(value, style: const TextStyle(color: Colors.white, fontSize: 15, fontWeight: FontWeight.bold)),
        ],
      ),
    );
  }
}
