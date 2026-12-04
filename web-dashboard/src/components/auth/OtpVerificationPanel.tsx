import React, { useEffect, useState } from 'react';
import { AlertCircle, ArrowLeft, ArrowRight, CheckCircle2, Loader2, MailCheck, RefreshCw } from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import { resolveAuthErrorMessage } from '../../lib/authValidation';
import { UserProfile } from '../../types/rbac';
import OtpCodeInput from './OtpCodeInput';

interface OtpVerificationPanelProps {
  email: string;
  lang: 'ar' | 'en';
  initialCooldownSeconds?: number;
  initialErrorCode?: string;
  onVerified: (data: { token?: string; user: UserProfile }) => void;
  onBack: () => void;
}

export default function OtpVerificationPanel({
  email,
  lang,
  initialCooldownSeconds = 60,
  initialErrorCode,
  onVerified,
  onBack
}: OtpVerificationPanelProps) {
  const isAr = lang === 'ar';
  const [code, setCode] = useState('');
  const [isVerifying, setIsVerifying] = useState(false);
  const [isResending, setIsResending] = useState(false);
  const [countdown, setCountdown] = useState(initialCooldownSeconds);
  const [errorMessage, setErrorMessage] = useState(
    initialErrorCode ? resolveAuthErrorMessage(initialErrorCode, lang) : ''
  );

  useEffect(() => {
    if (countdown <= 0) return;
    const timer = window.setInterval(() => {
      setCountdown(prev => (prev > 0 ? prev - 1 : 0));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [countdown]);

  const handleVerifySubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanCode = toLatinDigits(code).replace(/\D/g, '');
    if (cleanCode.length !== 6) {
      setErrorMessage(getTranslation(lang, 'auth.errors.otpIncomplete'));
      return;
    }

    setErrorMessage('');
    setIsVerifying(true);
    try {
      const res = await fetch('/api/auth/verify-email', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          email: toLatinDigits(email).trim(),
          code: cleanCode
        })
      });
      const data = await res.json().catch(() => null);
      if (!res.ok || !data?.user) {
        setErrorMessage(resolveAuthErrorMessage(data, lang, 'ERR_OTP_INVALID'));
        return;
      }

      toast.success(getTranslation(lang, 'auth.verifyEmail.verifiedSuccess'));
      onVerified({ token: data.token, user: data.user });
    } catch {
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsVerifying(false);
    }
  };

  const handleResend = async () => {
    if (isResending || countdown > 0) return;
    setErrorMessage('');
    setIsResending(true);
    try {
      const res = await fetch('/api/auth/send-verification-code', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: toLatinDigits(email).trim() })
      });
      const data = await res.json().catch(() => null);
      if (!res.ok) {
        if (typeof data?.retryAfterSeconds === 'number' && data.retryAfterSeconds > 0) {
          setCountdown(data.retryAfterSeconds);
        }
        setErrorMessage(resolveAuthErrorMessage(data, lang, 'ERR_OTP_ISSUE_FAILED'));
        return;
      }

      setCountdown(60);
      setCode('');
      toast.success(getTranslation(lang, 'auth.otp.resentSuccess'));
    } catch {
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsResending(false);
    }
  };

  const BackIcon = isAr ? ArrowRight : ArrowLeft;

  return (
    <div dir={isAr ? 'rtl' : 'ltr'} className="space-y-5">
      <div className="flex flex-col items-center text-center space-y-2.5">
        <span className="inline-flex items-center gap-1.5 rounded-full bg-primary/15 border border-primary/30 px-3 py-1 text-[11px] font-bold text-primary">
          <MailCheck size={14} />
          <span>{getTranslation(lang, 'auth.otp.badge')}</span>
        </span>
        <h2 className="text-lg font-bold text-zinc-100">
          {getTranslation(lang, 'auth.verifyEmail.title')}
        </h2>
        <p className="text-xs text-zinc-400 leading-relaxed">
          {getTranslation(lang, 'auth.verifyEmail.subtitle')}
        </p>
        <div
          dir="ltr"
          className="rounded-full border border-zinc-700/70 bg-zinc-950/70 px-3.5 py-1 text-xs font-semibold text-zinc-200"
        >
          {email}
        </div>
      </div>

      {errorMessage && (
        <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300 flex items-center gap-2.5">
          <AlertCircle size={16} className="shrink-0 text-rose-400" />
          <span>{errorMessage}</span>
        </div>
      )}

      <form onSubmit={handleVerifySubmit} className="space-y-4">
        <div className="space-y-2">
          <label className="block text-xs font-semibold text-zinc-300 text-start">
            {getTranslation(lang, 'auth.otp.codeLabel')}
          </label>
          <OtpCodeInput
            value={code}
            onChange={next => {
              setCode(next);
              if (errorMessage) setErrorMessage('');
            }}
            disabled={isVerifying}
            hasError={Boolean(errorMessage)}
            idPrefix="verify-email-otp"
          />
          <p className="text-[11px] text-zinc-400 text-start">
            {getTranslation(lang, 'auth.otp.expiresHint')}
          </p>
        </div>

        <button
          type="submit"
          disabled={isVerifying}
          className="w-full h-11 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-sm font-bold flex items-center justify-center gap-2 transition disabled:opacity-60 disabled:cursor-not-allowed cursor-pointer"
        >
          {isVerifying ? (
            <>
              <Loader2 size={16} className="animate-spin" />
              <span>{getTranslation(lang, 'auth.verifyEmail.verifying')}</span>
            </>
          ) : (
            <>
              <CheckCircle2 size={16} />
              <span>{getTranslation(lang, 'auth.verifyEmail.submitBtn')}</span>
            </>
          )}
        </button>
      </form>

      <div className="flex items-center justify-between gap-3 pt-2 border-t border-zinc-800/80 text-xs">
        <button
          type="button"
          onClick={handleResend}
          disabled={isResending || countdown > 0}
          className="inline-flex items-center gap-1.5 font-semibold text-primary hover:text-primary/80 disabled:text-zinc-500 disabled:cursor-not-allowed cursor-pointer"
        >
          <RefreshCw size={14} className={isResending ? 'animate-spin' : ''} />
          <span>
            {isResending
              ? getTranslation(lang, 'auth.otp.resending')
              : countdown > 0
                ? getTranslation(lang, 'auth.otp.resendIn').replace('{seconds}', formatLatinNumber(countdown))
                : getTranslation(lang, 'auth.otp.resendBtn')}
          </span>
        </button>

        <button
          type="button"
          onClick={onBack}
          className="inline-flex items-center gap-1 text-zinc-400 hover:text-zinc-200 cursor-pointer"
        >
          <BackIcon size={14} />
          <span>{getTranslation(lang, 'auth.verifyEmail.backToLogin')}</span>
        </button>
      </div>
    </div>
  );
}
