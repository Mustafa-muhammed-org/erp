import React, { useState, useEffect, useCallback } from 'react';
import { ShieldCheck, KeyRound, Lock, ShieldOff, Clock, RefreshCw } from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import {
  fetchPrivacyStatusApi,
  updatePrivacyLockApi,
  generateSupportTokenApi,
  revokeSupportAccessApi,
  TenantPrivacyStatus,
} from '../../services/tenantService';

interface TenantPrivacyCardProps {
  lang: 'ar' | 'en';
}

export default function TenantPrivacyCard({ lang }: TenantPrivacyCardProps) {
  const t = (key: string) => getTranslation(lang, `privacy.${key}`);
  const [status, setStatus] = useState<TenantPrivacyStatus | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isBusy, setIsBusy] = useState(false);
  const [generatedCode, setGeneratedCode] = useState<string | null>(null);
  const [generatedExpiresAt, setGeneratedExpiresAt] = useState<string | null>(null);
  const [remainingSeconds, setRemainingSeconds] = useState<number>(0);

  const loadStatus = useCallback(async () => {
    setIsLoading(true);
    try {
      const data = await fetchPrivacyStatusApi();
      setStatus(data);
      if (data.activeToken?.expiresAt) {
        const diff = Math.max(0, Math.floor((new Date(data.activeToken.expiresAt).getTime() - Date.now()) / 1000));
        setRemainingSeconds(diff);
      } else {
        setRemainingSeconds(0);
      }
    } catch {
      // Keep quiet on initial load if unauthenticated
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadStatus();
  }, [loadStatus]);

  useEffect(() => {
    const expiryIso = generatedExpiresAt || status?.activeToken?.expiresAt;
    if (!expiryIso) {
      setRemainingSeconds(0);
      return;
    }
    const tick = () => {
      const diff = Math.max(0, Math.floor((new Date(expiryIso).getTime() - Date.now()) / 1000));
      setRemainingSeconds(diff);
      if (diff === 0) {
        setGeneratedCode(null);
        setGeneratedExpiresAt(null);
      }
    };
    tick();
    const timer = setInterval(tick, 1000);
    return () => clearInterval(timer);
  }, [generatedExpiresAt, status?.activeToken?.expiresAt]);

  const handleToggleLock = async () => {
    if (!status) return;
    setIsBusy(true);
    try {
      const nextLock = !status.strictPrivacyLock;
      const res = await updatePrivacyLockApi(nextLock);
      if (!res.ok) {
        toast.error(getTranslation(lang, `errors.ERR.PRIVACY.${res.errorCode || 'ERR_UNKNOWN'}`));
        return;
      }
      setStatus((prev) => (prev ? { ...prev, strictPrivacyLock: nextLock } : prev));
      toast.success(nextLock ? t('lockEnabledToast') : t('lockDisabledToast'));
    } finally {
      setIsBusy(false);
    }
  };

  const handleGenerateCode = async () => {
    setIsBusy(true);
    try {
      const res = await generateSupportTokenApi();
      if (!res.ok || !res.supportCode) {
        toast.error(getTranslation(lang, `errors.ERR.PRIVACY.${res.errorCode || 'ERR_UNKNOWN'}`));
        return;
      }
      setGeneratedCode(res.supportCode);
      setGeneratedExpiresAt(res.expiresAt || null);
      toast.success(t('codeGeneratedToast'));
      await loadStatus();
    } finally {
      setIsBusy(false);
    }
  };

  const handleRevoke = async () => {
    setIsBusy(true);
    try {
      const res = await revokeSupportAccessApi();
      if (!res.ok) {
        toast.error(getTranslation(lang, `errors.ERR.PRIVACY.${res.errorCode || 'ERR_UNKNOWN'}`));
        return;
      }
      setGeneratedCode(null);
      setGeneratedExpiresAt(null);
      setRemainingSeconds(0);
      toast.success(t('revokedToast'));
      await loadStatus();
    } finally {
      setIsBusy(false);
    }
  };

  const mins = String(Math.floor(remainingSeconds / 60)).padStart(2, '0');
  const secs = String(remainingSeconds % 60).padStart(2, '0');

  return (
    <div className="bg-card rounded-xl border border-border p-5 space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3 pb-3.5 border-b border-border">
        <div className="flex items-center gap-2.5">
          <div className="w-8 h-8 rounded-lg bg-blue-50 dark:bg-blue-950/40 text-blue-600 dark:text-blue-400 flex items-center justify-center shrink-0">
            <ShieldCheck className="w-4 h-4" />
          </div>
          <div>
            <h4 className="text-sm font-bold text-foreground m-0">{t('cardTitle')}</h4>
            <p className="text-xs text-muted-foreground m-0">{t('cardSubtitle')}</p>
          </div>
        </div>
        <button
          type="button"
          onClick={() => void loadStatus()}
          disabled={isLoading}
          className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg border border-border text-xs font-semibold text-muted-foreground hover:text-foreground cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} />
        </button>
      </div>

      {/* Strict Privacy Lock Toggle */}
      <div className="flex items-center justify-between gap-4 p-3.5 rounded-xl bg-muted/40 border border-border">
        <div className="flex items-start gap-2.5">
          <Lock className="w-4 h-4 text-primary mt-0.5 shrink-0" />
          <div>
            <p className="text-xs font-bold text-foreground m-0">{t('strictLockLabel')}</p>
            <p className="text-[11px] text-muted-foreground m-0 mt-0.5">{t('strictLockDesc')}</p>
          </div>
        </div>
        <button
          type="button"
          data-testid="privacy-lock-toggle"
          disabled={isBusy || isLoading}
          onClick={handleToggleLock}
          className={`px-3.5 py-1.5 rounded-lg text-xs font-bold transition-colors cursor-pointer ${
            status?.strictPrivacyLock !== false
              ? 'bg-emerald-600 text-white hover:bg-emerald-700'
              : 'bg-amber-500 text-white hover:bg-amber-600'
          }`}
        >
          {status?.strictPrivacyLock !== false ? t('lockOn') : t('lockOff')}
        </button>
      </div>

      {/* Support Code Generator & Active Session */}
      {generatedCode && remainingSeconds > 0 && (
        <div className="p-4 rounded-xl bg-blue-50 dark:bg-blue-950/30 border border-blue-200 dark:border-blue-800 flex flex-wrap items-center justify-between gap-3">
          <div>
            <div className="text-[11px] font-bold text-blue-700 dark:text-blue-300">{t('activeCodeTitle')}</div>
            <div
              data-testid="generated-support-code"
              className="text-2xl font-black font-mono tracking-[0.35em] text-blue-950 dark:text-blue-100 tabular-nums mt-0.5"
              dir="ltr"
            >
              {generatedCode}
            </div>
            <div className="text-[11px] text-blue-700/80 dark:text-blue-300/80 mt-0.5">{t('readOnlyNote')}</div>
          </div>
          <div className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-white dark:bg-zinc-900 border border-blue-200 dark:border-blue-800 text-xs font-mono font-bold text-blue-700 dark:text-blue-300 tabular-nums" dir="ltr">
            <Clock className="w-3.5 h-3.5" />
            <span>{mins}:{secs}</span>
          </div>
        </div>
      )}

      <div className="flex flex-wrap items-center gap-2.5">
        <button
          type="button"
          data-testid="generate-support-code-btn"
          disabled={isBusy}
          onClick={handleGenerateCode}
          className="inline-flex items-center gap-2 h-9 px-4 rounded-lg bg-blue-600 hover:bg-blue-700 text-white text-xs font-bold transition-colors cursor-pointer disabled:opacity-50"
        >
          <KeyRound className="w-4 h-4" />
          <span>{t('generateCodeBtn')}</span>
        </button>

        <button
          type="button"
          data-testid="revoke-support-access-btn"
          disabled={isBusy}
          onClick={handleRevoke}
          className="inline-flex items-center gap-2 h-9 px-4 rounded-lg border border-red-300 dark:border-red-800 bg-red-50 dark:bg-red-950/30 text-red-700 dark:text-red-300 hover:bg-red-100 text-xs font-bold transition-colors cursor-pointer disabled:opacity-50"
        >
          <ShieldOff className="w-4 h-4" />
          <span>{t('revokeNowBtn')}</span>
        </button>
      </div>
    </div>
  );
}
