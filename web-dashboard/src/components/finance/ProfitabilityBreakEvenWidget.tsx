import React, { useCallback, useEffect, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  BarChart3,
  BrainCircuit,
  Building2,
  Calculator,
  CheckCircle2,
  Coins,
  DollarSign,
  RefreshCw,
  RotateCcw,
  TrendingUp,
} from '@/components/shared/icons';
import { Button } from '../ui/button';
import { useSettings } from '../../context/settings-context';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import {
  fetchProfitabilityInsightsApi,
  fetchProfitabilityReportApi,
  simulateProfitabilityWhatIfApi,
  translateExpenseApiError,
} from '../../services/profitabilityService';
import {
  ProfitabilityInsightsResponse,
  ProfitabilityReport,
  ProfitabilitySimulationResult,
} from '../../types/businessModules';
import { toast } from 'sonner';

interface ProfitabilityBreakEvenWidgetProps {
  lang: 'ar' | 'en';
  branchId?: string | null;
  fromDate?: string;
  toDate?: string;
  refreshNonce?: number;
}

export default function ProfitabilityBreakEvenWidget({
  lang,
  branchId,
  fromDate,
  toDate,
  refreshNonce = 0,
}: ProfitabilityBreakEvenWidgetProps) {
  const { formatMoney } = useSettings();
  const pt = useCallback(
    (key: string, fallback?: string) => getTranslation(lang, `expenses.profitEngine.${key}`, fallback),
    [lang]
  );

  const [report, setReport] = useState<ProfitabilityReport | null>(null);
  const [insights, setInsights] = useState<ProfitabilityInsightsResponse | null>(null);
  const [simResult, setSimResult] = useState<ProfitabilitySimulationResult | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  // Interactive What-If inputs (string state formatted in Latin digits)
  const [salesGrowthStr, setSalesGrowthStr] = useState('0');
  const [marginDeltaStr, setMarginDeltaStr] = useState('0');
  const [fixedDeltaStr, setFixedDeltaStr] = useState('0');
  const [variableDeltaStr, setVariableDeltaStr] = useState('0');
  const [simulating, setSimulating] = useState(false);

  const loadAll = useCallback(async () => {
    setLoading(true);
    setErrorMsg(null);
    try {
      const [rep, ins] = await Promise.all([
        fetchProfitabilityReportApi({ fromDate, toDate, branchId }),
        fetchProfitabilityInsightsApi({ fromDate, toDate, branchId }),
      ]);
      setReport(rep);
      setInsights(ins);
      setSimResult(null);
    } catch (err) {
      setErrorMsg(translateExpenseApiError(lang, err));
    } finally {
      setLoading(false);
    }
  }, [branchId, fromDate, lang, toDate]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      fetchProfitabilityReportApi({ fromDate, toDate, branchId }),
      fetchProfitabilityInsightsApi({ fromDate, toDate, branchId }),
    ])
      .then(([rep, ins]) => {
        if (cancelled) return;
        setReport(rep);
        setInsights(ins);
        setSimResult(null);
        setErrorMsg(null);
        setLoading(false);
      })
      .catch(err => {
        if (cancelled) return;
        setErrorMsg(translateExpenseApiError(lang, err));
        setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [branchId, fromDate, lang, refreshNonce, toDate]);

  const handleRunSimulation = async (e: React.FormEvent) => {
    e.preventDefault();
    if (simulating) return;
    setSimulating(true);
    try {
      const res = await simulateProfitabilityWhatIfApi({
        fromDate: fromDate || null,
        toDate: toDate || null,
        branchId: branchId && branchId !== 'ALL' ? branchId : null,
        salesGrowthDeltaPercent: Number(toLatinDigits(salesGrowthStr)) || 0,
        marginDeltaPercent: Number(toLatinDigits(marginDeltaStr)) || 0,
        fixedOverheadDelta: Number(toLatinDigits(fixedDeltaStr)) || 0,
        variableRatioDeltaPercent: Number(toLatinDigits(variableDeltaStr)) || 0,
      });
      setSimResult(res);
    } catch (err) {
      toast.error(translateExpenseApiError(lang, err));
    } finally {
      setSimulating(false);
    }
  };

  const handleResetSimulation = () => {
    setSalesGrowthStr('0');
    setMarginDeltaStr('0');
    setFixedDeltaStr('0');
    setVariableDeltaStr('0');
    setSimResult(null);
  };

  const renderInsightText = (item: ProfitabilityInsightsResponse['insights'][number]) => {
    let tpl = pt(`insight_${item.code}`, item.code);
    for (const [k, v] of Object.entries(item.metrics || {})) {
      const formatted = typeof v === 'number'
        ? (k.toLowerCase().includes('percent') ? formatLatinNumber(v, { maximumFractionDigits: 1 }) : formatMoney(v))
        : String(v);
      tpl = tpl.replace(`{${k}}`, formatted);
    }
    return tpl;
  };

  const getGroupLabel = (groupType: string) => {
    switch (groupType) {
      case 'Fixed':
        return getTranslation(lang, 'expenses.groupFixed');
      case 'Marketing':
        return getTranslation(lang, 'expenses.groupMarketing');
      case 'HiddenLoss':
        return getTranslation(lang, 'expenses.groupHiddenLoss');
      default:
        return getTranslation(lang, 'expenses.groupVariable');
    }
  };

  if (loading && !report) {
    return (
      <div className="rounded-2xl border border-border bg-card p-6 space-y-4 animate-pulse">
        <div className="h-5 w-56 bg-muted rounded" />
        <div className="grid grid-cols-1 md:grid-cols-4 gap-3">
          <div className="h-24 bg-muted rounded-xl" />
          <div className="h-24 bg-muted rounded-xl" />
          <div className="h-24 bg-muted rounded-xl" />
          <div className="h-24 bg-muted rounded-xl" />
        </div>
      </div>
    );
  }

  if (errorMsg) {
    return (
      <div className="rounded-2xl border border-destructive/30 bg-destructive/10 p-4 flex items-center justify-between gap-3 text-xs text-destructive font-semibold">
        <span className="flex items-center gap-2">
          <AlertCircle size={16} />
          <span>{errorMsg}</span>
        </span>
        <Button type="button" variant="outline" size="sm" onClick={() => void loadAll()}>
          <RefreshCw size={14} />
        </Button>
      </div>
    );
  }

  if (!report) return null;

  const isPositiveNet = report.trueNetProfit >= 0;
  const breakEvenPctClamped = Math.min(100, Math.max(0, report.breakEvenProgressPercent));

  return (
    <div className="space-y-4">
      {/* Header Card */}
      <div className="rounded-2xl border border-border bg-card p-5 space-y-5 shadow-2xs">
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border pb-4">
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary border border-primary/20 flex items-center justify-center shrink-0">
              <BarChart3 size={20} />
            </div>
            <div>
              <h3 className="text-base font-bold text-foreground m-0">{pt('title')}</h3>
              <p className="text-xs text-muted-foreground m-0 mt-0.5">{pt('subtitle')}</p>
            </div>
          </div>

          <Button
            type="button"
            variant="outline"
            size="sm"
            onClick={() => void loadAll()}
            disabled={loading}
            className="gap-1.5"
          >
            <RefreshCw size={14} className={loading ? 'animate-spin' : ''} />
            <span>{getTranslation(lang, 'expenses.applyFiltersBtn')}</span>
          </Button>
        </div>

        {/* Core P&L Strip */}
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
          <div className="rounded-xl border border-border bg-muted/40 p-4 space-y-1">
            <div className="text-xs font-semibold text-muted-foreground">{pt('netSalesExclTax')}</div>
            <div className="text-lg font-extrabold text-foreground tabular-nums" dir="ltr">
              {formatMoney(report.netSalesExclTax)}
            </div>
            <div className="text-[11px] text-muted-foreground tabular-nums">
              {pt('collectedVsCredit')
                .replace('{collected}', formatMoney(report.collectedSales))
                .replace('{credit}', formatMoney(report.creditAndInstallmentSales))}
            </div>
          </div>

          <div className="rounded-xl border border-border bg-muted/40 p-4 space-y-1">
            <div className="text-xs font-semibold text-muted-foreground">
              {pt('grossProfit').replace('{margin}', formatLatinNumber(report.grossMarginPercent))}
            </div>
            <div className="text-lg font-extrabold text-foreground tabular-nums" dir="ltr">
              {formatMoney(report.grossProfit)}
            </div>
            <div className="text-[11px] text-muted-foreground tabular-nums" dir="ltr">
              {pt('cogs')}: {formatMoney(report.totalCogs)}
            </div>
          </div>

          <div className="rounded-xl border border-border bg-rose-500/5 border-rose-500/20 p-4 space-y-1">
            <div className="text-xs font-semibold text-rose-600 dark:text-rose-400">{pt('operatingExpenses')}</div>
            <div className="text-lg font-extrabold text-rose-600 dark:text-rose-400 tabular-nums" dir="ltr">
              -{formatMoney(report.totalOperatingExpenses + report.totalUnlinkedLosses)}
            </div>
            <div className="text-[11px] text-muted-foreground tabular-nums">
              {pt('unlinkedLosses')}: <span dir="ltr">{formatMoney(report.totalUnlinkedLosses)}</span>
            </div>
          </div>

          <div
            className={`rounded-xl border p-4 space-y-1 ${
              isPositiveNet
                ? 'bg-emerald-500/10 border-emerald-500/25'
                : 'bg-rose-500/10 border-rose-500/25'
            }`}
          >
            <div className={`text-xs font-semibold ${isPositiveNet ? 'text-emerald-700 dark:text-emerald-300' : 'text-rose-700 dark:text-rose-300'}`}>
              {pt('trueNetProfit').replace('{margin}', formatLatinNumber(report.netProfitMarginPercent))}
            </div>
            <div
              className={`text-lg font-extrabold tabular-nums ${
                isPositiveNet ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'
              }`}
              dir="ltr"
            >
              {formatMoney(report.trueNetProfit)}
            </div>
            <div className="text-[11px] text-muted-foreground tabular-nums">
              {pt('dailyBurnRate')}: <span dir="ltr">{formatMoney(report.dailyBurnRate)}</span>
            </div>
          </div>
        </div>

        {/* Break-Even & Burn Gauge */}
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
          <div className="lg:col-span-2 rounded-xl border border-border p-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                <TrendingUp size={16} className="text-primary" />
                <span className="text-xs font-bold text-foreground">{pt('breakEvenTarget')}</span>
              </div>
              <span className="text-xs font-semibold text-muted-foreground tabular-nums">
                {pt('contributionMarginLabel').replace('{pct}', formatLatinNumber(report.contributionMarginRatioPercent))}
              </span>
            </div>

            {report.breakEvenRevenueTarget !== null && report.breakEvenRevenueTarget !== undefined ? (
              <>
                <div className="flex items-baseline justify-between gap-2">
                  <span className="text-base font-extrabold text-primary tabular-nums" dir="ltr">
                    {formatMoney(report.breakEvenRevenueTarget)}
                  </span>
                  <span className={`text-xs font-bold tabular-nums ${report.isBreakEvenReached ? 'text-emerald-600 dark:text-emerald-400' : 'text-amber-600 dark:text-amber-400'}`}>
                    {(report.isBreakEvenReached ? pt('breakEvenReached') : pt('breakEvenProgress')).replace(
                      '{pct}',
                      formatLatinNumber(report.breakEvenProgressPercent)
                    )}
                  </span>
                </div>
                <div className="h-2.5 w-full rounded-full bg-muted overflow-hidden">
                  <div
                    className={`h-full rounded-full transition-all ${
                      report.isBreakEvenReached ? 'bg-emerald-500' : 'bg-primary'
                    }`}
                    style={{ width: `${breakEvenPctClamped}%` }}
                  />
                </div>
              </>
            ) : (
              <div className="text-xs font-semibold text-amber-600 dark:text-amber-400 flex items-center gap-1.5">
                <AlertTriangle size={14} />
                <span>{pt('breakEvenUnreachable')}</span>
              </div>
            )}

            {/* Expense Groups Breakdown */}
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-2 border-t border-border/70">
              {report.groupBreakdown.map(g => (
                <div key={g.groupType} className="rounded-lg bg-muted/50 p-2.5">
                  <div className="text-[11px] font-semibold text-muted-foreground truncate">
                    {getGroupLabel(g.groupType)}
                  </div>
                  <div className="text-xs font-bold text-foreground mt-1 tabular-nums" dir="ltr">
                    {formatMoney(g.amount)}
                  </div>
                  <div className="text-[10px] text-muted-foreground tabular-nums">
                    {formatLatinNumber(g.sharePercent)}%
                  </div>
                </div>
              ))}
            </div>

            {((report.repairRevenue ?? 0) > 0 || (report.repairPartsCost ?? 0) > 0) && (
              <div className="grid grid-cols-3 gap-2 pt-2 border-t border-border/70">
                <div className="rounded-lg bg-muted/40 p-2.5">
                  <div className="text-[11px] font-semibold text-muted-foreground truncate">
                    {getTranslation(lang, 'repairs.kpiRepairRevenue')}
                  </div>
                  <div className="text-xs font-bold text-emerald-600 dark:text-emerald-400 mt-1 tabular-nums" dir="ltr">
                    {formatMoney(report.repairRevenue ?? 0)}
                  </div>
                </div>
                <div className="rounded-lg bg-muted/40 p-2.5">
                  <div className="text-[11px] font-semibold text-muted-foreground truncate">
                    {getTranslation(lang, 'repairs.laborFeeLabel')}
                  </div>
                  <div className="text-xs font-bold text-foreground mt-1 tabular-nums" dir="ltr">
                    {formatMoney(report.repairLaborRevenue ?? 0)}
                  </div>
                </div>
                <div className="rounded-lg bg-muted/40 p-2.5">
                  <div className="text-[11px] font-semibold text-muted-foreground truncate">
                    {getTranslation(lang, 'repairs.kpiPartsCost')}
                  </div>
                  <div className="text-xs font-bold text-rose-600 dark:text-rose-400 mt-1 tabular-nums" dir="ltr">
                    {formatMoney(report.repairPartsCost ?? 0)}
                  </div>
                </div>
              </div>
            )}
          </div>

          {/* Smart Burn & Anomaly Insights */}
          <div className="rounded-xl border border-border p-4 space-y-3">
            <div className="flex items-center gap-2">
              <BrainCircuit size={16} className="text-primary" />
              <span className="text-xs font-bold text-foreground">{pt('insightsTitle')}</span>
            </div>

            {!insights || insights.insights.length === 0 ? (
              <div className="text-xs text-muted-foreground flex items-center gap-2 py-2">
                <CheckCircle2 size={15} className="text-emerald-500 shrink-0" />
                <span>{pt('noInsights')}</span>
              </div>
            ) : (
              <div className="space-y-2">
                {insights.insights.map((ins, i) => (
                  <div
                    key={`${ins.code}_${i}`}
                    className={`rounded-lg border px-3 py-2 text-[11px] font-semibold flex items-start gap-2 ${
                      ins.severity === 'CRITICAL'
                        ? 'bg-rose-500/10 border-rose-500/25 text-rose-700 dark:text-rose-300'
                        : ins.severity === 'WARNING'
                        ? 'bg-amber-500/10 border-amber-500/25 text-amber-800 dark:text-amber-300'
                        : 'bg-primary/10 border-primary/20 text-foreground'
                    }`}
                  >
                    <AlertTriangle size={13} className="shrink-0 mt-0.5" />
                    <span>{renderInsightText(ins)}</span>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>

        {/* Top Drivers & Branch Breakdown */}
        {(report.topExpenseCategories.length > 0 || report.branchBreakdown.length > 0) && (
          <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
            {report.topExpenseCategories.length > 0 && (
              <div className="rounded-xl border border-border p-4 space-y-2.5">
                <div className="text-xs font-bold text-foreground flex items-center gap-1.5">
                  <Coins size={15} className="text-primary" />
                  <span>{pt('topDriversTitle')}</span>
                </div>
                <div className="divide-y divide-border/70">
                  {report.topExpenseCategories.slice(0, 5).map((cat, idx) => (
                    <div key={`${cat.categoryCode}_${idx}`} className="py-2 flex items-center justify-between gap-2 text-xs">
                      <div className="min-w-0">
                        <span className="font-semibold text-foreground truncate block" dir="auto">
                          {cat.categoryCode ? getTranslation(lang, `expenses.categoryNames.${cat.categoryCode}`, cat.categoryName) : cat.categoryName}
                        </span>
                        <span className="text-[10px] text-muted-foreground">{getGroupLabel(cat.groupType)}</span>
                      </div>
                      <div className="text-end shrink-0 tabular-nums">
                        <span className="font-bold text-foreground block" dir="ltr">{formatMoney(cat.amount)}</span>
                        <span className="text-[10px] text-muted-foreground">{formatLatinNumber(cat.sharePercent)}%</span>
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {report.branchBreakdown.length > 0 && (
              <div className="rounded-xl border border-border p-4 space-y-2.5">
                <div className="text-xs font-bold text-foreground flex items-center gap-1.5">
                  <Building2 size={15} className="text-primary" />
                  <span>{pt('branchCostTitle')}</span>
                </div>
                <div className="divide-y divide-border/70">
                  {report.branchBreakdown.map((br, idx) => (
                    <div key={`${br.branchId || 'br'}_${idx}`} className="py-2 flex items-center justify-between gap-2 text-xs">
                      <span className="font-semibold text-foreground" dir="auto">{br.branchName}</span>
                      <div className="text-end tabular-nums">
                        <span className="font-bold text-foreground block" dir="ltr">{formatMoney(br.totalAmount)}</span>
                        <span className="text-[10px] text-muted-foreground">
                          {pt('allocatedPart')}: <span dir="ltr">{formatMoney(br.allocatedAmount)}</span> · {pt('directPart')}: <span dir="ltr">{formatMoney(br.unallocatedDirectAmount)}</span>
                        </span>
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}
          </div>
        )}
      </div>

      {/* Non-Mutating Interactive What-If Simulator */}
      <form onSubmit={handleRunSimulation} className="rounded-2xl border border-border bg-card p-5 space-y-4 shadow-2xs">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary flex items-center justify-center border border-primary/20">
              <Calculator size={18} />
            </div>
            <div>
              <h4 className="text-sm font-bold text-foreground m-0">{pt('simulatorTitle')}</h4>
              <p className="text-xs text-muted-foreground m-0">{pt('simulatorSubtitle')}</p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <Button type="button" variant="outline" size="sm" onClick={handleResetSimulation} className="gap-1">
              <RotateCcw size={13} />
              <span>{pt('resetSimulationBtn')}</span>
            </Button>
            <Button type="submit" size="sm" disabled={simulating} className="gap-1.5">
              <DollarSign size={14} />
              <span>{pt('runSimulationBtn')}</span>
            </Button>
          </div>
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
          <div>
            <label className="block text-[11px] font-semibold text-muted-foreground mb-1">{pt('simSalesGrowth')}</label>
            <input
              type="text"
              inputMode="decimal"
              dir="ltr"
              value={salesGrowthStr}
              onChange={e => setSalesGrowthStr(toLatinDigits(e.target.value))}
              className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs font-semibold tabular-nums"
            />
          </div>

          <div>
            <label className="block text-[11px] font-semibold text-muted-foreground mb-1">{pt('simMarginDelta')}</label>
            <input
              type="text"
              inputMode="decimal"
              dir="ltr"
              value={marginDeltaStr}
              onChange={e => setMarginDeltaStr(toLatinDigits(e.target.value))}
              className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs font-semibold tabular-nums"
            />
          </div>

          <div>
            <label className="block text-[11px] font-semibold text-muted-foreground mb-1">{pt('simFixedDelta')}</label>
            <input
              type="text"
              inputMode="decimal"
              dir="ltr"
              value={fixedDeltaStr}
              onChange={e => setFixedDeltaStr(toLatinDigits(e.target.value))}
              className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs font-semibold tabular-nums"
            />
          </div>

          <div>
            <label className="block text-[11px] font-semibold text-muted-foreground mb-1">{pt('simVariableDelta')}</label>
            <input
              type="text"
              inputMode="decimal"
              dir="ltr"
              value={variableDeltaStr}
              onChange={e => setVariableDeltaStr(toLatinDigits(e.target.value))}
              className="w-full h-9 rounded-xl border border-input bg-background px-3 text-xs font-semibold tabular-nums"
            />
          </div>
        </div>

        {simResult && (
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3 pt-3 border-t border-border">
            <div className="rounded-xl bg-muted/50 p-3">
              <div className="text-[11px] text-muted-foreground">{pt('simNetProfitLabel')}</div>
              <div className={`text-sm font-extrabold mt-1 tabular-nums ${simResult.isProfitable ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'}`} dir="ltr">
                {formatMoney(simResult.simulatedTrueNetProfit)}
              </div>
            </div>

            <div className="rounded-xl bg-muted/50 p-3">
              <div className="text-[11px] text-muted-foreground">{pt('simProfitDeltaLabel')}</div>
              <div className={`text-sm font-extrabold mt-1 tabular-nums ${simResult.simulatedNetProfitDelta >= 0 ? 'text-emerald-600 dark:text-emerald-400' : 'text-rose-600 dark:text-rose-400'}`} dir="ltr">
                {simResult.simulatedNetProfitDelta >= 0 ? '+' : ''}
                {formatMoney(simResult.simulatedNetProfitDelta)}
              </div>
            </div>

            <div className="rounded-xl bg-muted/50 p-3">
              <div className="text-[11px] text-muted-foreground">{pt('simBreakEvenLabel')}</div>
              <div className="text-sm font-extrabold text-foreground mt-1 tabular-nums" dir="ltr">
                {simResult.simulatedBreakEvenRevenue != null ? formatMoney(simResult.simulatedBreakEvenRevenue) : '—'}
              </div>
            </div>

            <div className="rounded-xl bg-muted/50 p-3">
              <div className="text-[11px] text-muted-foreground">{pt('simDailyBurnLabel')}</div>
              <div className="text-sm font-extrabold text-foreground mt-1 tabular-nums" dir="ltr">
                {formatMoney(simResult.simulatedDailyBurnRate)}
              </div>
            </div>
          </div>
        )}
      </form>
    </div>
  );
}
