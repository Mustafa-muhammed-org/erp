import React, { useEffect, useState } from 'react';
import { Building2, Loader2, ShieldAlert, TrendingUp } from '@/components/shared/icons';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { formatLatinNumber } from '../../lib/formatters';
import { getTranslation } from '../../lib/i18n';
import { useBranch } from '../../context/BranchContext';
import { useSettings } from '../../context/settings-context';

export interface BranchComparisonRow {
  branchId: string;
  code: string;
  name: string;
  city?: string | null;
  isMainBranch: boolean;
  invoicesCount: number;
  totalRevenue: number;
  netProfit: number;
  treasuryCashBalance: number;
  treasuryBankBalance: number;
  treasuryTotalBalance: number;
  openShiftsCount: number;
  warehousesCount: number;
}

export interface BranchesComparisonResponse {
  period: string;
  canViewProfits: boolean;
  consolidatedRevenue: number;
  consolidatedNetProfit: number;
  consolidatedInvoicesCount: number;
  consolidatedTreasuryBalance: number;
  branches: BranchComparisonRow[];
}

interface BranchComparisonPanelProps {
  lang: 'ar' | 'en';
  period: string;
  customDateFrom?: string;
  customDateTo?: string;
  refreshTrigger?: number;
}

export const BranchComparisonPanel: React.FC<BranchComparisonPanelProps> = ({
  lang,
  period,
  customDateFrom,
  customDateTo,
  refreshTrigger = 0,
}) => {
  const { branches, activeBranchId, isAllBranchesMode, switchBranch } = useBranch();
  const { formatMoney } = useSettings();
  const [data, setData] = useState<BranchesComparisonResponse | null>(null);
  const [isLoading, setIsLoading] = useState<boolean>(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const shouldRender = branches.length > 1 || isAllBranchesMode;

  useEffect(() => {
    if (!shouldRender) return;
    let active = true;
    setIsLoading(true);
    setErrorMsg(null);

    const qs = new URLSearchParams();
    qs.set('period', period || 'month');
    if (period === 'custom' && customDateFrom && customDateTo) {
      qs.set('fromDate', customDateFrom);
      qs.set('toDate', customDateTo);
    }

    fetch(`/api/dashboard/branches-comparison?${qs.toString()}`, {
      method: 'GET',
      headers: getTenantAuthHeaders(),
    })
      .then(async (res) => {
        const body = await res.json().catch(() => null);
        if (!res.ok || body?.success === false) {
          const domain = body?.domain || 'BRANCH';
          const code = body?.errorCode || 'ERR_BRANCH_COMPARISON_FAILED';
          const err = new Error(code) as Error & { domain?: string; errorCode?: string };
          err.domain = domain;
          err.errorCode = code;
          throw err;
        }
        return (body?.data || body) as BranchesComparisonResponse;
      })
      .then((payload) => {
        if (active) setData(payload);
      })
      .catch((err: any) => {
        if (!active) return;
        const code = typeof err?.errorCode === 'string' ? err.errorCode : '';
        const domain = typeof err?.domain === 'string' ? err.domain : 'BRANCH';
        const translated = code
          ? getTranslation(lang, `errors.ERR.${domain}.${code}`, '')
          : '';
        setErrorMsg(translated || getTranslation(lang, 'branches.comparisonLoadError'));
      })
      .finally(() => {
        if (active) setIsLoading(false);
      });

    return () => {
      active = false;
    };
  }, [shouldRender, period, customDateFrom, customDateTo, refreshTrigger, activeBranchId, lang]);

  if (!shouldRender) {
    return null;
  }

  return (
    <div className="rounded-2xl border border-border shadow-2xs bg-muted/60 p-5 space-y-4 dark:bg-muted/50">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <TrendingUp size={16} className="shrink-0 text-primary dark:text-indigo-300" />
          <h3 className="text-[13px] font-bold text-foreground m-0">
            {getTranslation(lang, 'branches.comparisonTitle')}
          </h3>
        </div>

        {data && (
          <div className="flex flex-wrap items-center gap-3 text-xs">
            <div className="px-3 py-1.5 rounded-lg bg-card/80 font-semibold">
              <span className="text-muted-foreground">{getTranslation(lang, 'branches.consolidatedRevenueLabel')}: </span>
              <span className="font-extrabold text-foreground tabular-nums">
                {formatMoney(data.consolidatedRevenue)}
              </span>
            </div>
            <div className="px-3 py-1.5 rounded-lg bg-card/80 font-semibold">
              <span className="text-muted-foreground">{getTranslation(lang, 'branches.consolidatedTreasuryLabel')}: </span>
              <span className="font-extrabold text-foreground tabular-nums">
                {formatMoney(data.consolidatedTreasuryBalance)}
              </span>
            </div>
          </div>
        )}
      </div>

      {isLoading ? (
        <div className="py-6 flex items-center justify-center gap-2 text-xs text-muted-foreground">
          <Loader2 size={16} className="animate-spin text-primary" />
          <span>{getTranslation(lang, 'branches.loadingLabel')}</span>
        </div>
      ) : errorMsg ? (
        <div className="p-3 rounded-lg bg-destructive/10 border border-destructive/30 text-destructive text-xs font-semibold flex items-center gap-2">
          <ShieldAlert size={14} />
          <span>{errorMsg}</span>
        </div>
      ) : data && data.branches.length > 0 ? (
        <div className="overflow-x-auto">
          <table className="w-full text-xs border-collapse">
            <thead>
              <tr className="text-muted-foreground">
                <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colBranch')}</th>
                <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colInvoices')}</th>
                <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colRevenue')}</th>
                {data.canViewProfits && (
                  <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colNetProfit')}</th>
                )}
                <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colTreasury')}</th>
                <th className="py-2.5 px-3 text-start font-bold">{getTranslation(lang, 'branches.colShiftsWarehouses')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border/60">
              {data.branches.map((row) => {
                const isSelected = !isAllBranchesMode && activeBranchId === row.branchId;
                return (
                  <tr
                    key={row.branchId}
                    onClick={() => switchBranch(row.branchId)}
                    className={`cursor-pointer transition-colors ${
                      isSelected ? 'bg-primary/[0.07]' : 'hover:bg-card/70'
                    }`}
                  >
                    <td className="py-3 px-3">
                      <div className="flex items-center gap-2">
                        <Building2 size={14} className={isSelected ? 'text-primary' : 'text-muted-foreground'} />
                        <span className="px-1.5 py-0.5 rounded bg-card font-mono text-[10px] font-bold" dir="ltr">
                          {row.code}
                        </span>
                        <span className="font-bold text-foreground" dir="auto">
                          {row.name}
                        </span>
                        {row.city && (
                          <span className="text-[11px] text-muted-foreground">({row.city})</span>
                        )}
                      </div>
                    </td>
                    <td className="py-3 px-3 font-bold tabular-nums">{formatLatinNumber(row.invoicesCount)}</td>
                    <td className="py-3 px-3 font-bold tabular-nums text-foreground">
                      {formatMoney(row.totalRevenue)}
                    </td>
                    {data.canViewProfits && (
                      <td
                        className={`py-3 px-3 font-bold tabular-nums ${
                          row.netProfit >= 0 ? 'text-emerald-600 dark:text-emerald-400' : 'text-destructive'
                        }`}
                      >
                        {formatMoney(row.netProfit)}
                      </td>
                    )}
                    <td className="py-3 px-3 font-bold tabular-nums text-foreground">
                      {formatMoney(row.treasuryTotalBalance)}
                    </td>
                    <td className="py-3 px-3 text-muted-foreground tabular-nums">
                      {formatLatinNumber(row.openShiftsCount)} / {formatLatinNumber(row.warehousesCount)}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : null}
    </div>
  );
};
