import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Clock,
  CheckCircle2,
  Hand,
  CalendarClock,
  Loader2,
  Save,
  AlertCircle,
  Moon
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import { toLatinDigits } from '../../lib/formatters';
import { getAuthToken } from '../../services/purchasesService';
import {
  fetchShiftConfiguration,
  resolveShiftErrorMessage,
  saveShiftConfiguration
} from '../../services/shiftService';
import {
  ShiftAutomationMode,
  ShiftConfigurationDto,
  ShiftOpeningBalancePolicy
} from '../../types/shifts';
import { Button } from '../ui/button';
import { Input } from '../ui/input';

interface ShiftAutomationSettingsCardProps {
  lang: 'ar' | 'en';
  currencyCode: string;
}

const DEFAULT_CONFIG: ShiftConfigurationDto = {
  shiftMode: 'Manual',
  autoOpenTime: '09:00',
  autoCloseTime: '23:30',
  autoOpeningBalancePolicy: 'CarryOverExpected',
  fixedOpeningAmount: 0,
  allowManualOverride: true,
  timezone: 'Asia/Baghdad',
  crossesMidnight: false,
  isWithinScheduledWindow: false
};

export default function ShiftAutomationSettingsCard({
  lang,
  currencyCode
}: ShiftAutomationSettingsCardProps) {
  const t = useCallback(
    (subKey: string) => getTranslation(lang, `shifts.settings.${subKey}`),
    [lang]
  );

  const [config, setConfig] = useState<ShiftConfigurationDto>(DEFAULT_CONFIG);
  const [fixedAmountInput, setFixedAmountInput] = useState('0');
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [errorMsg, setErrorMsg] = useState('');

  useEffect(() => {
    const token = getAuthToken();
    if (!token) return;

    let cancelled = false;
    setLoading(true);
    setErrorMsg('');

    fetchShiftConfiguration()
      .then((dto) => {
        if (cancelled) return;
        setConfig(dto);
        setFixedAmountInput(String(dto.fixedOpeningAmount ?? 0));
      })
      .catch((err) => {
        if (cancelled) return;
        setErrorMsg(resolveShiftErrorMessage(lang, err, 'shifts.settings.loadError'));
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [lang]);

  const crossesMidnight = useMemo(() => {
    if (!config.autoOpenTime || !config.autoCloseTime) return false;
    return config.autoCloseTime < config.autoOpenTime;
  }, [config.autoOpenTime, config.autoCloseTime]);

  const isSameTimeError = Boolean(
    config.shiftMode === 'Automatic' &&
    config.autoOpenTime &&
    config.autoCloseTime &&
    config.autoOpenTime === config.autoCloseTime
  );

  const handleSave = async () => {
    if (saving) return;
    setErrorMsg('');

    const parsedAmount = Number(toLatinDigits(fixedAmountInput || '0'));
    if (
      isSameTimeError ||
      Number.isNaN(parsedAmount) ||
      parsedAmount < 0
    ) {
      setErrorMsg(t('invalidScheduleClient'));
      return;
    }

    setSaving(true);
    try {
      const updated = await saveShiftConfiguration({
        shiftMode: config.shiftMode,
        autoOpenTime: config.autoOpenTime,
        autoCloseTime: config.autoCloseTime,
        autoOpeningBalancePolicy: config.autoOpeningBalancePolicy,
        fixedOpeningAmount: parsedAmount,
        allowManualOverride: config.allowManualOverride,
        timezone: config.timezone || 'Asia/Baghdad'
      });
      setConfig(updated);
      setFixedAmountInput(String(updated.fixedOpeningAmount ?? 0));
      toast.success(t('savedToast'));
    } catch (err) {
      const msg = resolveShiftErrorMessage(lang, err, 'shifts.errors.closeFailed');
      setErrorMsg(msg);
      toast.error(msg);
    } finally {
      setSaving(false);
    }
  };

  const policies: ShiftOpeningBalancePolicy[] = ['CarryOverExpected', 'FixedFloat', 'Zero'];
  const modes: Array<{ value: ShiftAutomationMode; titleKey: string; descKey: string; icon: React.ReactNode }> = [
    {
      value: 'Manual',
      titleKey: 'manualTitle',
      descKey: 'manualDesc',
      icon: <Hand className="w-4 h-4" />
    },
    {
      value: 'Automatic',
      titleKey: 'automaticTitle',
      descKey: 'automaticDesc',
      icon: <CalendarClock className="w-4 h-4" />
    }
  ];

  return (
    <div className="bg-card border border-border rounded-xl p-5 space-y-4">
      <div className="flex items-start justify-between gap-3 border-b border-border pb-3">
        <div className="flex items-start gap-2.5">
          <span className="text-primary mt-0.5 shrink-0">
            <Clock className="w-4 h-4" />
          </span>
          <div>
            <h3 className="text-base font-bold text-foreground m-0">{t('title')}</h3>
            <p className="text-xs text-muted-foreground m-0 mt-0.5">{t('subtitle')}</p>
          </div>
        </div>
        {loading && <Loader2 className="w-4 h-4 animate-spin text-muted-foreground shrink-0" />}
      </div>

      {errorMsg && (
        <div role="alert" className="p-3 rounded-lg border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex items-center gap-2">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{errorMsg}</span>
        </div>
      )}

      {/* Visual 2-Option Mode Toggle Cards */}
      <div className="space-y-2">
        <label className="block text-xs font-semibold text-muted-foreground">
          {t('modeLabel')}
        </label>
        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          {modes.map((m) => {
            const selected = config.shiftMode === m.value;
            return (
              <button
                key={m.value}
                type="button"
                onClick={() => setConfig(prev => ({ ...prev, shiftMode: m.value }))}
                className={`text-start p-4 rounded-xl border transition-all cursor-pointer flex items-start gap-3 ${
                  selected
                    ? 'border-primary bg-primary/8 ring-1 ring-primary/30'
                    : 'border-border bg-background hover:bg-muted/40'
                }`}
              >
                <div
                  className={`w-9 h-9 rounded-lg flex items-center justify-center shrink-0 border ${
                    selected
                      ? 'bg-primary text-primary-foreground border-primary'
                      : 'bg-muted text-muted-foreground border-border'
                  }`}
                >
                  {m.icon}
                </div>
                <div className="min-w-0 flex-1 space-y-1">
                  <div className="flex items-center justify-between gap-2">
                    <span className="text-sm font-bold text-foreground">{t(m.titleKey)}</span>
                    {selected && <CheckCircle2 className="w-4 h-4 text-primary shrink-0" />}
                  </div>
                  <p className="text-xs text-muted-foreground leading-relaxed m-0">
                    {t(m.descKey)}
                  </p>
                </div>
              </button>
            );
          })}
        </div>
      </div>

      {/* Automatic Schedule Settings */}
      {config.shiftMode === 'Automatic' && (
        <div className="p-4 rounded-xl border border-primary/25 bg-primary/[0.03] space-y-4">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 items-end">
            <div>
              <label className="block text-xs font-semibold text-foreground mb-1.5">
                {t('openTimeLabel')}
              </label>
              <Input
                type="time"
                dir="ltr"
                value={config.autoOpenTime}
                onChange={(e) => setConfig(prev => ({ ...prev, autoOpenTime: e.target.value }))}
                className="h-10 tabular-nums bg-background"
              />
            </div>

            <div>
              <div className="flex items-center justify-between gap-2 mb-1.5">
                <label className="text-xs font-semibold text-foreground">
                  {t('closeTimeLabel')}
                </label>
                {crossesMidnight ? (
                  <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-bold bg-amber-500/15 text-amber-700 dark:text-amber-300 border border-amber-500/30">
                    <Moon className="w-3 h-3 shrink-0" />
                    <span>{t('crossesMidnightBadge')}</span>
                  </span>
                ) : (
                  <span className="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-semibold bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25">
                    {t('sameDayWindowBadge')}
                  </span>
                )}
              </div>
              <Input
                type="time"
                dir="ltr"
                value={config.autoCloseTime}
                onChange={(e) => setConfig(prev => ({ ...prev, autoCloseTime: e.target.value }))}
                className="h-10 tabular-nums bg-background"
              />
            </div>
          </div>

          {isSameTimeError && (
            <p className="text-xs font-semibold text-destructive m-0">
              {t('invalidScheduleClient')}
            </p>
          )}

          {/* Opening Balance Policy */}
          <div className="space-y-2">
            <label className="block text-xs font-semibold text-foreground">
              {t('policyLabel')}
            </label>
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5">
              {policies.map((pol) => {
                const active = config.autoOpeningBalancePolicy === pol;
                return (
                  <button
                    key={pol}
                    type="button"
                    onClick={() => setConfig(prev => ({ ...prev, autoOpeningBalancePolicy: pol }))}
                    className={`p-3 rounded-lg border text-start text-xs font-semibold transition-all cursor-pointer flex items-center justify-between gap-2 ${
                      active
                        ? 'border-primary bg-primary/10 text-primary'
                        : 'border-border bg-background text-muted-foreground hover:text-foreground'
                    }`}
                  >
                    <span>{t(`policies.${pol}`)}</span>
                    {active && <CheckCircle2 className="w-3.5 h-3.5 shrink-0" />}
                  </button>
                );
              })}
            </div>
          </div>

          {config.autoOpeningBalancePolicy === 'FixedFloat' && (
            <div className="max-w-xs">
              <label className="block text-xs font-semibold text-foreground mb-1.5">
                {t('fixedAmountLabel')} ({currencyCode})
              </label>
              <Input
                type="number"
                min="0"
                step="250"
                dir="ltr"
                value={fixedAmountInput}
                onChange={(e) => setFixedAmountInput(toLatinDigits(e.target.value))}
                className="h-10 tabular-nums bg-background"
              />
            </div>
          )}

          {/* Allow Manual Override Switch */}
          <div className="flex items-center justify-between gap-4 p-3 rounded-lg border border-border bg-background">
            <div className="min-w-0">
              <p className="text-xs font-bold text-foreground m-0">{t('allowOverrideLabel')}</p>
              <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{t('allowOverrideDesc')}</p>
            </div>
            <button
              type="button"
              role="switch"
              aria-checked={config.allowManualOverride}
              onClick={() =>
                setConfig(prev => ({ ...prev, allowManualOverride: !prev.allowManualOverride }))
              }
              className={`relative inline-flex h-6 w-11 shrink-0 cursor-pointer rounded-full border-2 border-transparent transition-colors ${
                config.allowManualOverride ? 'bg-primary' : 'bg-muted-foreground/30'
              }`}
            >
              <span
                className={`pointer-events-none inline-block h-5 w-5 rounded-full bg-white shadow transform transition-transform ${
                  config.allowManualOverride
                    ? 'ltr:translate-x-5 rtl:-translate-x-5'
                    : 'translate-x-0'
                }`}
              />
            </button>
          </div>

          <p className="text-[11px] text-muted-foreground m-0">
            {t('timezoneNote')}
          </p>
        </div>
      )}

      <div className="flex justify-end pt-2 border-t border-border">
        <Button
          type="button"
          onClick={handleSave}
          disabled={saving || isSameTimeError || !getAuthToken()}
          className="h-9 px-4 text-xs font-bold gap-1.5 rounded-lg"
        >
          {saving ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Save className="w-3.5 h-3.5" />}
          <span>{saving ? t('savingBtn') : t('saveBtn')}</span>
        </Button>
      </div>
    </div>
  );
}
