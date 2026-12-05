import 'package:decimal/decimal.dart';
import 'package:flutter/material.dart';
import '../l10n/expense_strings.dart';
import '../models/expense_profit_models.dart';
import '../services/api_client.dart';

class OperatingExpensesScreen extends StatefulWidget {
  const OperatingExpensesScreen({super.key});

  @override
  State<OperatingExpensesScreen> createState() => _OperatingExpensesScreenState();
}

class _OperatingExpensesScreenState extends State<OperatingExpensesScreen>
    with SingleTickerProviderStateMixin {
  final ApiClient _api = ApiClient();
  late final TabController _tabController;

  bool _isLoading = true;
  String? _errorMessage;
  List<ExpenseCategoryModel> _categories = [];
  List<ExpenseVoucherModel> _vouchers = [];
  List<RecurringExpenseModel> _recurringRules = [];
  List<ExpenseBudgetStatusModel> _budgets = [];
  ProfitabilityReportModel? _profitability;
  List<ProfitabilityInsightModel> _insights = [];

  @override
  void initState() {
    super.initState();
    _tabController = TabController(length: 3, vsync: this);
    _loadAll();
  }

  @override
  void dispose() {
    _tabController.dispose();
    super.dispose();
  }

  Future<void> _loadAll() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final results = await Future.wait([
        _api.getExpenseCategories(),
        _api.getExpenseVouchers(),
        _api.getExpenseBudgets(),
        _api.getProfitabilityReport(),
        _api.getProfitabilityInsights(),
        _api.getRecurringExpenses(),
      ]);

      if (!mounted) return;
      setState(() {
        _categories = results[0] as List<ExpenseCategoryModel>;
        _vouchers = results[1] as List<ExpenseVoucherModel>;
        _budgets = results[2] as List<ExpenseBudgetStatusModel>;
        _profitability = results[3] as ProfitabilityReportModel;
        _insights = results[4] as List<ProfitabilityInsightModel>;
        _recurringRules = results[5] as List<RecurringExpenseModel>;
        _isLoading = false;
      });
    } on BatchApiException catch (e) {
      if (!mounted) return;
      setState(() {
        _errorMessage = ExpenseStrings.of(context).errorForCode(e.errorCode);
        _isLoading = false;
      });
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _errorMessage = ExpenseStrings.of(context).errorForCode('ERR_NETWORK');
        _isLoading = false;
      });
    }
  }

  Future<void> _seedDefaults() async {
    final s = ExpenseStrings.of(context);
    try {
      final seeded = await _api.seedDefaultExpenseCategories(s.isAr ? 'ar' : 'en');
      if (!mounted) return;
      setState(() => _categories = seeded);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(s.seedSuccess)),
      );
      await _loadAll();
    } on BatchApiException catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(s.errorForCode(e.errorCode)), backgroundColor: Colors.redAccent),
      );
    }
  }

  Future<void> _openCreateVoucherDialog() async {
    final s = ExpenseStrings.of(context);
    String? selectedCatId = _categories.isNotEmpty ? _categories.first.id : null;
    String paymentSource = 'CashDrawer';
    bool autoApprove = true;
    final amountCtrl = TextEditingController();
    final shiftCtrl = TextEditingController();
    final beneficiaryCtrl = TextEditingController();
    final notesCtrl = TextEditingController();

    final created = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setDialogState) => AlertDialog(
          backgroundColor: const Color(0xFF0F172A),
          title: Text(s.newExpenseBtn, style: const TextStyle(color: Colors.white, fontSize: 16)),
          content: SizedBox(
            width: 420,
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  DropdownButtonFormField<String?>(
                    value: selectedCatId,
                    dropdownColor: const Color(0xFF1E293B),
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.categoryLabel, labelStyle: const TextStyle(color: Colors.white70)),
                    items: _categories
                        .map((c) => DropdownMenuItem<String?>(
                              value: c.id,
                              child: Text(s.isAr ? (c.nameAr ?? c.name) : c.name),
                            ))
                        .toList(),
                    onChanged: (v) => setDialogState(() => selectedCatId = v),
                  ),
                  const SizedBox(height: 10),
                  DropdownButtonFormField<String>(
                    value: paymentSource,
                    dropdownColor: const Color(0xFF1E293B),
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.paymentSourceLabel, labelStyle: const TextStyle(color: Colors.white70)),
                    items: ['CashDrawer', 'BankAccount', 'EWallet', 'OwnerLoan', 'External']
                        .map((src) => DropdownMenuItem(value: src, child: Text(s.sourceLabel(src))))
                        .toList(),
                    onChanged: (v) => setDialogState(() => paymentSource = v ?? 'CashDrawer'),
                  ),
                  if (paymentSource == 'CashDrawer') ...[
                    const SizedBox(height: 10),
                    TextField(
                      controller: shiftCtrl,
                      style: const TextStyle(color: Colors.white),
                      decoration: InputDecoration(labelText: s.shiftIdLabel, labelStyle: const TextStyle(color: Colors.white70)),
                    ),
                  ],
                  const SizedBox(height: 10),
                  TextField(
                    controller: amountCtrl,
                    keyboardType: const TextInputType.numberWithOptions(decimal: true),
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.amountLabel, labelStyle: const TextStyle(color: Colors.white70)),
                  ),
                  const SizedBox(height: 10),
                  TextField(
                    controller: beneficiaryCtrl,
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.beneficiaryLabel, labelStyle: const TextStyle(color: Colors.white70)),
                  ),
                  const SizedBox(height: 10),
                  TextField(
                    controller: notesCtrl,
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.notesLabel, labelStyle: const TextStyle(color: Colors.white70)),
                  ),
                  const SizedBox(height: 8),
                  CheckboxListTile(
                    value: autoApprove,
                    contentPadding: EdgeInsets.zero,
                    title: Text(s.autoApproveLabel, style: const TextStyle(color: Colors.white70, fontSize: 13)),
                    onChanged: (v) => setDialogState(() => autoApprove = v ?? true),
                  ),
                ],
              ),
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(s.cancelBtn)),
            ElevatedButton(
              onPressed: () async {
                final parsed = Decimal.tryParse(amountCtrl.text.trim());
                if (parsed == null || parsed <= Decimal.zero) return;
                try {
                  await _api.createExpenseVoucher(
                    categoryId: selectedCatId,
                    amount: parsed,
                    paymentSource: paymentSource,
                    shiftId: shiftCtrl.text.trim(),
                    beneficiaryName: beneficiaryCtrl.text.trim(),
                    notes: notesCtrl.text.trim(),
                    autoApprove: autoApprove,
                  );
                  if (ctx.mounted) Navigator.of(ctx).pop(true);
                } on BatchApiException catch (e) {
                  if (mounted) {
                    ScaffoldMessenger.of(context).showSnackBar(
                      SnackBar(content: Text(s.errorForCode(e.errorCode)), backgroundColor: Colors.redAccent),
                    );
                  }
                }
              },
              child: Text(s.saveBtn),
            ),
          ],
        ),
      ),
    );

    if (created == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.createSuccess)));
      await _loadAll();
    }
  }

  Future<void> _reverseVoucherDialog(ExpenseVoucherModel v) async {
    final s = ExpenseStrings.of(context);
    final reasonCtrl = TextEditingController();
    final reversed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        backgroundColor: const Color(0xFF0F172A),
        title: Text('${s.reversalTitle} (${v.voucherNumber})', style: const TextStyle(color: Colors.white, fontSize: 15)),
        content: TextField(
          controller: reasonCtrl,
          style: const TextStyle(color: Colors.white),
          decoration: InputDecoration(labelText: s.reversalReasonLabel, labelStyle: const TextStyle(color: Colors.white70)),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(s.cancelBtn)),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: Colors.amber.shade700),
            onPressed: () async {
              if (reasonCtrl.text.trim().length < 3) return;
              try {
                await _api.reverseExpenseVoucher(v.id, reasonCtrl.text.trim());
                if (ctx.mounted) Navigator.of(ctx).pop(true);
              } on BatchApiException catch (e) {
                if (mounted) {
                  ScaffoldMessenger.of(context).showSnackBar(
                    SnackBar(content: Text(s.errorForCode(e.errorCode)), backgroundColor: Colors.redAccent),
                  );
                }
              }
            },
            child: Text(s.confirmReverseBtn),
          ),
        ],
      ),
    );

    if (reversed == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.reverseSuccess)));
      await _loadAll();
    }
  }

  Future<void> _confirmRecurringDialog(RecurringExpenseModel rule) async {
    final s = ExpenseStrings.of(context);
    final amountCtrl = TextEditingController(text: rule.amount.toString());
    final shiftCtrl = TextEditingController();
    final notesCtrl = TextEditingController();
    String selectedSource = 'CashDrawer';

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setDialogState) => AlertDialog(
          backgroundColor: const Color(0xFF0F172A),
          title: Text('${s.recurringConfirmTitle}: ${rule.title}', style: const TextStyle(color: Colors.white, fontSize: 15)),
          content: SizedBox(
            width: 390,
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    children: [
                      Text(s.nextDueLabel, style: const TextStyle(color: Colors.white54, fontSize: 12)),
                      Directionality(
                        textDirection: TextDirection.ltr,
                        child: Text(
                          formatDueDateDDMMYYYY(rule.nextDueDate),
                          style: const TextStyle(color: Color(0xFF38BDF8), fontWeight: FontWeight.bold, fontSize: 13),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 10),
                  DropdownButtonFormField<String>(
                    value: selectedSource,
                    dropdownColor: const Color(0xFF1E293B),
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.paymentSourceLabel, labelStyle: const TextStyle(color: Colors.white70)),
                    items: ['CashDrawer', 'BankAccount', 'EWallet', 'OwnerLoan', 'External']
                        .map((src) => DropdownMenuItem(value: src, child: Text(s.sourceLabel(src))))
                        .toList(),
                    onChanged: (v) => setDialogState(() => selectedSource = v ?? 'CashDrawer'),
                  ),
                  if (selectedSource == 'CashDrawer') ...[
                    const SizedBox(height: 10),
                    TextField(
                      controller: shiftCtrl,
                      style: const TextStyle(color: Colors.white),
                      decoration: InputDecoration(labelText: s.shiftIdLabel, labelStyle: const TextStyle(color: Colors.white70)),
                    ),
                  ],
                  const SizedBox(height: 10),
                  TextField(
                    controller: amountCtrl,
                    keyboardType: const TextInputType.numberWithOptions(decimal: true),
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.amountLabel, labelStyle: const TextStyle(color: Colors.white70)),
                  ),
                  const SizedBox(height: 10),
                  TextField(
                    controller: notesCtrl,
                    style: const TextStyle(color: Colors.white),
                    decoration: InputDecoration(labelText: s.notesLabel, labelStyle: const TextStyle(color: Colors.white70)),
                  ),
                ],
              ),
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.of(ctx).pop(false), child: Text(s.cancelBtn)),
            ElevatedButton(
              onPressed: () async {
                final parsed = Decimal.tryParse(amountCtrl.text.trim());
                if (parsed == null || parsed <= Decimal.zero) return;
                try {
                  await _api.confirmRecurringExpense(
                    rule.id,
                    actualAmount: parsed,
                    paymentSource: selectedSource,
                    shiftId: shiftCtrl.text.trim(),
                    notes: notesCtrl.text.trim(),
                  );
                  if (ctx.mounted) Navigator.of(ctx).pop(true);
                } on BatchApiException catch (e) {
                  if (mounted) {
                    ScaffoldMessenger.of(context).showSnackBar(
                      SnackBar(content: Text(s.errorForCode(e.errorCode)), backgroundColor: Colors.redAccent),
                    );
                  }
                }
              },
              child: Text(s.confirmPaymentBtn),
            ),
          ],
        ),
      ),
    );

    if (confirmed == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.recurringConfirmSuccess)));
      await _loadAll();
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = ExpenseStrings.of(context);

    return Directionality(
      textDirection: s.isAr ? TextDirection.rtl : TextDirection.ltr,
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                const Icon(Icons.account_balance_outlined, color: Color(0xFF38BDF8), size: 22),
                const SizedBox(width: 10),
                Expanded(
                  child: Text(
                    s.screenTitle,
                    style: const TextStyle(color: Colors.white, fontSize: 18, fontWeight: FontWeight.bold),
                  ),
                ),
                OutlinedButton.icon(
                  onPressed: _seedDefaults,
                  icon: const Icon(Icons.auto_awesome, size: 16),
                  label: Text(s.seedDefaultsBtn),
                ),
                const SizedBox(width: 8),
                ElevatedButton.icon(
                  onPressed: _openCreateVoucherDialog,
                  icon: const Icon(Icons.add, size: 16),
                  label: Text(s.newExpenseBtn),
                ),
                const SizedBox(width: 8),
                IconButton(
                  onPressed: _loadAll,
                  tooltip: s.refreshBtn,
                  icon: const Icon(Icons.refresh, color: Colors.white70),
                ),
              ],
            ),
            const SizedBox(height: 12),
            TabBar(
              controller: _tabController,
              indicatorColor: const Color(0xFF38BDF8),
              labelColor: const Color(0xFF38BDF8),
              unselectedLabelColor: Colors.white54,
              tabs: [
                Tab(text: s.tabVouchers),
                Tab(text: s.tabRecurring),
                Tab(text: s.tabProfitability),
              ],
            ),
            const SizedBox(height: 12),
            Expanded(
              child: _isLoading
                  ? const Center(child: CircularProgressIndicator())
                  : _errorMessage != null
                      ? Center(
                          child: Column(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              const Icon(Icons.error_outline, color: Colors.redAccent, size: 42),
                              const SizedBox(height: 10),
                              Text(_errorMessage!, style: const TextStyle(color: Colors.redAccent)),
                              const SizedBox(height: 12),
                              ElevatedButton(onPressed: _loadAll, child: Text(s.retryBtn)),
                            ],
                          ),
                        )
                      : TabBarView(
                          controller: _tabController,
                          children: [
                            _buildVouchersTab(s),
                            _buildRecurringTab(s),
                            _buildProfitabilityTab(s),
                          ],
                        ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildVouchersTab(ExpenseStrings s) {
    if (_vouchers.isEmpty) {
      return Center(
        child: Text(s.noVouchers, style: const TextStyle(color: Colors.white54, fontSize: 14)),
      );
    }

    return ListView.separated(
      itemCount: _vouchers.length,
      separatorBuilder: (_, __) => const SizedBox(height: 8),
      itemBuilder: (_, idx) {
        final v = _vouchers[idx];
        final st = v.status.toUpperCase();
        final isPosted = st == 'APPROVED' || st == 'POSTED';
        final isReversed = st == 'REVERSED' || st == 'VOIDED';
        final isReversal = st == 'REVERSAL';

        return Container(
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: const Color(0xFF0F172A),
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: const Color(0xFF1E293B)),
          ),
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Text(v.voucherNumber, style: const TextStyle(color: Color(0xFF38BDF8), fontWeight: FontWeight.bold)),
                        const SizedBox(width: 8),
                        Container(
                          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                          decoration: BoxDecoration(
                            color: const Color(0xFF1E293B),
                            borderRadius: BorderRadius.circular(6),
                          ),
                          child: Text(s.groupLabel(v.groupType), style: const TextStyle(color: Colors.white70, fontSize: 11)),
                        ),
                        const SizedBox(width: 6),
                        Text(v.categoryName, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.w600)),
                      ],
                    ),
                    const SizedBox(height: 4),
                    Text(
                      '${s.sourceLabel(v.paymentSource)} • ${v.beneficiaryName ?? '-'}',
                      style: const TextStyle(color: Colors.white54, fontSize: 12),
                    ),
                  ],
                ),
              ),
              Column(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  Text(
                    '${v.amount} ${v.currency}',
                    style: TextStyle(
                      color: isReversed ? Colors.white38 : Colors.redAccent.shade100,
                      fontWeight: FontWeight.bold,
                      decoration: isReversed ? TextDecoration.lineThrough : null,
                    ),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    isPosted
                        ? s.statusApproved
                        : isReversal
                            ? s.statusReversal
                            : isReversed
                                ? s.statusReversed
                                : s.statusDraft,
                    style: TextStyle(
                      color: isPosted ? Colors.greenAccent : isReversal ? Colors.amberAccent : Colors.white54,
                      fontSize: 11,
                    ),
                  ),
                ],
              ),
              const SizedBox(width: 10),
              if (st == 'DRAFT')
                IconButton(
                  tooltip: s.approveBtn,
                  icon: const Icon(Icons.check_circle_outline, color: Colors.greenAccent),
                  onPressed: () async {
                    try {
                      await _api.approveExpenseVoucher(v.id);
                      if (mounted) {
                        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(s.approveSuccess)));
                        await _loadAll();
                      }
                    } on BatchApiException catch (e) {
                      if (mounted) {
                        ScaffoldMessenger.of(context).showSnackBar(
                          SnackBar(content: Text(s.errorForCode(e.errorCode)), backgroundColor: Colors.redAccent),
                        );
                      }
                    }
                  },
                )
              else if (isPosted && v.reversalOfExpenseId == null)
                IconButton(
                  tooltip: s.reverseBtn,
                  icon: const Icon(Icons.undo_rounded, color: Colors.amberAccent),
                  onPressed: () => _reverseVoucherDialog(v),
                ),
            ],
          ),
        );
      },
    );
  }

  Widget _buildRecurringTab(ExpenseStrings s) {
    if (_recurringRules.isEmpty) {
      return Center(
        child: Text(s.noRecurringRules, style: const TextStyle(color: Colors.white54, fontSize: 14)),
      );
    }

    return ListView.separated(
      itemCount: _recurringRules.length,
      separatorBuilder: (_, __) => const SizedBox(height: 8),
      itemBuilder: (_, idx) {
        final r = _recurringRules[idx];
        final formattedNextDue = formatDueDateDDMMYYYY(r.nextDueDate);
        final formattedLastRun = r.lastExecutedDate != null && r.lastExecutedDate!.isNotEmpty
            ? formatDueDateDDMMYYYY(r.lastExecutedDate)
            : s.neverExecutedLabel;

        return Container(
          padding: const EdgeInsets.all(14),
          decoration: BoxDecoration(
            color: const Color(0xFF0F172A),
            borderRadius: BorderRadius.circular(12),
            border: Border.all(
              color: r.isDue ? Colors.amber.withOpacity(0.6) : const Color(0xFF1E293B),
            ),
          ),
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Text(r.title, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold)),
                        const SizedBox(width: 8),
                        Container(
                          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                          decoration: BoxDecoration(
                            color: const Color(0xFF1E293B),
                            borderRadius: BorderRadius.circular(6),
                          ),
                          child: Text(
                            s.scheduleLabel(r.frequency, r.dayOfMonth, r.intervalDays),
                            style: const TextStyle(color: Colors.white70, fontSize: 11),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 6),
                    Wrap(
                      spacing: 14,
                      runSpacing: 4,
                      children: [
                        Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text('${s.nextDueLabel}: ', style: const TextStyle(color: Colors.white54, fontSize: 12)),
                            Directionality(
                              textDirection: TextDirection.ltr,
                              child: Text(
                                formattedNextDue,
                                style: TextStyle(
                                  color: r.isDue ? Colors.amberAccent : const Color(0xFF38BDF8),
                                  fontWeight: FontWeight.bold,
                                  fontSize: 12,
                                ),
                              ),
                            ),
                          ],
                        ),
                        Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text('${s.lastRunLabel}: ', style: const TextStyle(color: Colors.white54, fontSize: 12)),
                            if (r.lastExecutedDate != null && r.lastExecutedDate!.isNotEmpty)
                              Directionality(
                                textDirection: TextDirection.ltr,
                                child: Text(
                                  formattedLastRun,
                                  style: const TextStyle(color: Colors.white70, fontSize: 12),
                                ),
                              )
                            else
                              Text(
                                formattedLastRun,
                                style: const TextStyle(color: Colors.white54, fontSize: 12),
                              ),
                          ],
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              Column(
                crossAxisAlignment: CrossAxisAlignment.end,
                children: [
                  Text('${r.amount}', style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold)),
                  const SizedBox(height: 4),
                  Text(
                    !r.isActive ? s.pausedBadge : (r.isDue ? s.dueBadge : s.scheduledBadge),
                    style: TextStyle(
                      color: !r.isActive ? Colors.white38 : (r.isDue ? Colors.amberAccent : Colors.greenAccent),
                      fontSize: 11,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                ],
              ),
              const SizedBox(width: 10),
              if (r.isActive)
                ElevatedButton.icon(
                  onPressed: () => _confirmRecurringDialog(r),
                  icon: const Icon(Icons.check_circle_outline, size: 15),
                  label: Text(r.isDue ? s.confirmPaymentBtn : s.executeNowBtn),
                ),
            ],
          ),
        );
      },
    );
  }

  Widget _buildProfitabilityTab(ExpenseStrings s) {
    final p = _profitability;
    if (p == null) {
      return Center(child: Text(s.noVouchers, style: const TextStyle(color: Colors.white54)));
    }

    return ListView(
      children: [
        Wrap(
          spacing: 10,
          runSpacing: 10,
          children: [
            _metricCard(s.netSalesLabel, p.netSalesExclTax.toString(), Colors.white),
            _metricCard(s.grossProfitLabel, '${p.grossProfit} (${p.grossMarginPercent}%)', const Color(0xFF38BDF8)),
            _metricCard(s.operatingExpensesLabel, p.totalOperatingExpenses.toString(), Colors.amberAccent),
            _metricCard(s.unlinkedLossesLabel, p.totalUnlinkedLosses.toString(), Colors.orangeAccent),
            _metricCard(
              s.trueNetProfitLabel,
              '${p.trueNetProfit} (${p.netProfitMarginPercent}%)',
              p.trueNetProfit >= Decimal.zero ? Colors.greenAccent : Colors.redAccent,
            ),
            _metricCard(s.dailyBurnLabel, p.dailyBurnRate.toString(), Colors.amberAccent),
            _metricCard(
              s.breakEvenTargetLabel,
              p.breakEvenRevenueTarget != null
                  ? '${p.breakEvenRevenueTarget} (${p.breakEvenProgressPercent}%)'
                  : s.breakEvenUnreachable,
              const Color(0xFF38BDF8),
            ),
          ],
        ),
        const SizedBox(height: 16),
        Text(s.insightsTitle, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 15)),
        const SizedBox(height: 8),
        if (_insights.isEmpty)
          Text(s.noInsights, style: const TextStyle(color: Colors.white54, fontSize: 12))
        else
          ..._insights.map(
            (ins) => Container(
              margin: const EdgeInsets.only(bottom: 6),
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: const Color(0xFF0F172A),
                borderRadius: BorderRadius.circular(10),
                border: Border.all(
                  color: ins.severity == 'CRITICAL'
                      ? Colors.redAccent.withOpacity(0.5)
                      : ins.severity == 'WARNING'
                          ? Colors.amber.withOpacity(0.5)
                          : const Color(0xFF1E293B),
                ),
              ),
              child: Text(s.formatInsight(ins.code, ins.metrics), style: const TextStyle(color: Colors.white, fontSize: 13)),
            ),
          ),
        if (_budgets.isNotEmpty) ...[
          const SizedBox(height: 16),
          Text(s.budgetsTitle, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 15)),
          const SizedBox(height: 8),
          ..._budgets.map(
            (b) => Container(
              margin: const EdgeInsets.only(bottom: 6),
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: const Color(0xFF0F172A),
                borderRadius: BorderRadius.circular(10),
                border: Border.all(color: const Color(0xFF1E293B)),
              ),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Text(b.categoryName, style: const TextStyle(color: Colors.white, fontWeight: FontWeight.w600)),
                  Text(
                    '${b.spentThisMonth} / ${b.limitAmount} (${b.utilizationPercent}%)',
                    style: TextStyle(
                      color: b.isExceeded ? Colors.redAccent : b.isWarning ? Colors.amberAccent : Colors.greenAccent,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ],
      ],
    );
  }

  Widget _metricCard(String label, String value, Color valueColor) {
    return Container(
      width: 220,
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: const Color(0xFF0F172A),
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: const Color(0xFF1E293B)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(label, style: const TextStyle(color: Colors.white54, fontSize: 11)),
          const SizedBox(height: 6),
          Text(value, style: TextStyle(color: valueColor, fontSize: 14, fontWeight: FontWeight.bold)),
        ],
      ),
    );
  }
}
