import React, { useEffect, useState } from 'react';
import { AlertCircle, CheckCircle2, Eye, EyeOff, KeyRound, Loader2, Mail, RefreshCw, ShieldCheck, X } from '@/components/shared/icons';
import { toast } from 'sonner';
import { getTranslation } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import {
  isStrongPracticalPassword,
  normalizePracticalPassword,
  resolveAuthErrorMessage,
  STRONG_MIN_PASSWORD_LENGTH
} from '../../lib/authValidation';
import OtpCodeInput from './OtpCodeInput';

interface ForgotPasswordDialogProps {
  isOpen: boolean;
  lang: 'ar' | 'en';
  initialEmail?: string;
  onClose: () => void;
  onResetCompleted?: (email: string) => void;
}

export default function ForgotPasswordDialog({
  isOpen,
  lang,
  initialEmail = '',
  onClose,
  onResetCompleted
}: ForgotPasswordDialogProps) {
  const isAr = lang === 'ar';
  const [step, setStep] = useState<'email' | 'reset'>('email');
  const [email, setEmail] = useState(() =>
    initialEmail.includes('@') ? toLatinDigits(initialEmail).trim() : ''
  );
  const [code, setCode] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [isLoading, setIsLoading] = useState(false);
  const [countdown, setCountdown] = useState(0);
  const [errorMessage, setErrorMessage] = useState('');
  const [infoMessage, setInfoMessage] = useState('');

  useEffect(() => {
    if (!isOpen || countdown <= 0) return;
    const timer = window.setInterval(() => {
      setCountdown(prev => (prev > 0 ? prev - 1 : 0));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [isOpen, countdown]);

  useEffect(() => {
    if (!isOpen) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !isLoading) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [isOpen, isLoading, onClose]);

  if (!isOpen) return null;

  const cleanEmail = toLatinDigits(email).trim().toLowerCase();

  const requestResetOtp = async (isResend: boolean) => {
    if (!cleanEmail) {
      setErrorMessage(getTranslation(lang, 'auth.errors.emailRequired'));
      return;
    }

    setErrorMessage('');
    setIsLoading(true);
    try {
      const res = await fetch('/api/auth/forgot-password', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: cleanEmail })
      });
      const data = await res.json().catch(() => null);
      if (!res.ok) {
        if (typeof data?.retryAfterSeconds === 'number' && data.retryAfterSeconds > 0) {
          setCountdown(data.retryAfterSeconds);
        }
        setErrorMessage(resolveAuthErrorMessage(data, lang, 'ERR_OTP_ISSUE_FAILED'));
        return;
      }

      setStep('reset');
      setCountdown(60);
      setInfoMessage(getTranslation(lang, 'auth.otp.resetCodeSent'));
      if (isResend) {
        setCode('');
        toast.success(getTranslation(lang, 'auth.otp.resentSuccess'));
      }
    } catch {
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  };

  const handleSendStepSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    await requestResetOtp(false);
  };

  const handleResetStepSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage('');

    const cleanCode = toLatinDigits(code).replace(/\D/g, '');
    if (cleanCode.length !== 6) {
      setErrorMessage(getTranslation(lang, 'auth.errors.otpIncomplete'));
      return;
    }

    const cleanNew = normalizePracticalPassword(newPassword);
    const cleanConfirm = normalizePracticalPassword(confirmPassword);
    if (!isStrongPracticalPassword(cleanNew)) {
      setErrorMessage(
        resolveAuthErrorMessage(
          { errorCode: 'ERR_PASSWORD_TOO_WEAK', details: { minLength: STRONG_MIN_PASSWORD_LENGTH } },
          lang
        )
      );
      return;
    }

    if (cleanNew !== cleanConfirm) {
      setErrorMessage(getTranslation(lang, 'auth.errors.passwordMismatch'));
      return;
    }

    setIsLoading(true);
    try {
      const res = await fetch('/api/auth/reset-password', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          email: cleanEmail,
          code: cleanCode,
          newPassword: cleanNew
        })
      });
      const data = await res.json().catch(() => null);
      if (!res.ok) {
        setErrorMessage(resolveAuthErrorMessage(data, lang, 'ERR_OTP_INVALID'));
        return;
      }

      toast.success(getTranslation(lang, 'auth.resetPassword.successNotice'));
      onResetCompleted?.(cleanEmail);
      onClose();
    } catch {
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div
      className="fixed inset-0 z-[99999] flex items-center justify-center bg-black/75 backdrop-blur-sm p-4"
      dir={isAr ? 'rtl' : 'ltr'}
      onClick={() => {
        if (!isLoading) onClose();
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        className="w-full max-w-[440px] rounded-2xl border border-zinc-800 bg-zinc-900 p-6 text-zinc-100 shadow-2xl space-y-5"
        onClick={e => e.stopPropagation()}
      >
        <div className="flex items-start justify-between gap-3">
          <div className="space-y-1">
            <span className="inline-flex items-center gap-1.5 rounded-full bg-primary/15 border border-primary/30 px-2.5 py-0.5 text-[11px] font-bold text-primary">
              <ShieldCheck size={13} />
              <span>{getTranslation(lang, 'auth.otp.badge')}</span>
            </span>
            <h2 className="text-base font-bold text-zinc-100">
              {getTranslation(lang, 'auth.forgotPassword.title')}
            </h2>
            <p className="text-xs text-zinc-400">
              {step === 'email'
                ? getTranslation(lang, 'auth.forgotPassword.subtitleStep1')
                : getTranslation(lang, 'auth.forgotPassword.subtitleStep2')}
            </p>
          </div>
          <button
            type="button"
            onClick={() => {
              if (!isLoading) onClose();
            }}
            aria-label={getTranslation(lang, 'auth.resetPassword.closeBtn')}
            className="rounded-lg p-1.5 text-zinc-400 hover:bg-zinc-800 hover:text-zinc-200 cursor-pointer"
          >
            <X size={18} />
          </button>
        </div>

        {errorMessage && (
          <div className="rounded-xl border border-rose-500/30 bg-rose-500/10 p-3 text-xs text-rose-300 flex items-center gap-2.5">
            <AlertCircle size={16} className="shrink-0 text-rose-400" />
            <span>{errorMessage}</span>
          </div>
        )}

        {step === 'email' ? (
          <form onSubmit={handleSendStepSubmit} className="space-y-4">
            <div className="space-y-1.5">
              <label className="block text-xs font-semibold text-zinc-300 text-start">
                {getTranslation(lang, 'auth.forgotPassword.emailLabel')}
              </label>
              <div className="relative">
                <input
                  type="email"
                  required
                  dir="ltr"
                  autoFocus
                  value={email}
                  onChange={e => {
                    setEmail(toLatinDigits(e.target.value));
                    if (errorMessage) setErrorMessage('');
                  }}
                  placeholder={getTranslation(lang, 'auth.forgotPassword.emailPlaceholder')}
                  className="w-full h-11 ps-10 pe-3 rounded-xl border border-zinc-700 bg-zinc-950/80 text-sm text-zinc-100 outline-none focus:border-primary focus:ring-2 focus:ring-primary/30 text-start"
                />
                <Mail size={16} className="absolute start-3 top-1/2 -translate-y-1/2 text-zinc-500 pointer-events-none" />
              </div>
            </div>

            <div className="flex items-center gap-2.5 pt-1">
              <button
                type="button"
                disabled={isLoading}
                onClick={onClose}
                className="h-11 px-4 rounded-xl border border-zinc-700 text-xs font-semibold text-zinc-300 hover:bg-zinc-800 cursor-pointer"
              >
                {getTranslation(lang, 'auth.resetPassword.closeBtn')}
              </button>
              <button
                type="submit"
                disabled={isLoading}
                className="flex-1 h-11 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-sm font-bold flex items-center justify-center gap-2 disabled:opacity-60 cursor-pointer"
              >
                {isLoading ? (
                  <>
                    <Loader2 size={16} className="animate-spin" />
                    <span>{getTranslation(lang, 'auth.forgotPassword.sending')}</span>
                  </>
                ) : (
                  <>
                    <KeyRound size={16} />
                    <span>{getTranslation(lang, 'auth.forgotPassword.sendCodeBtn')}</span>
                  </>
                )}
              </button>
            </div>
          </form>
        ) : (
          <form onSubmit={handleResetStepSubmit} className="space-y-4">
            {infoMessage && (
              <div className="rounded-xl border border-emerald-500/30 bg-emerald-500/10 p-3 text-xs text-emerald-300 flex items-center gap-2.5">
                <CheckCircle2 size={16} className="shrink-0 text-emerald-400" />
                <span>{infoMessage}</span>
              </div>
            )}

            <div className="space-y-1.5">
              <div className="flex items-center justify-between text-xs">
                <label className="font-semibold text-zinc-300">
                  {getTranslation(lang, 'auth.otp.codeLabel')}
                </label>
                <span dir="ltr" className="text-[11px] text-zinc-400">
                  {cleanEmail}
                </span>
              </div>
              <OtpCodeInput
                value={code}
                onChange={next => {
                  setCode(next);
                  if (errorMessage) setErrorMessage('');
                }}
                disabled={isLoading}
                hasError={Boolean(errorMessage)}
                idPrefix="reset-password-otp"
              />
            </div>

            <div className="space-y-1.5">
              <label className="block text-xs font-semibold text-zinc-300 text-start">
                {getTranslation(lang, 'auth.resetPassword.newPasswordLabel')}
              </label>
              <div className="relative">
                <input
                  type={showPassword ? 'text' : 'password'}
                  required
                  dir="ltr"
                  autoComplete="new-password"
                  value={newPassword}
                  onChange={e => setNewPassword(toLatinDigits(e.target.value))}
                  className="w-full h-11 px-3 pe-10 rounded-xl border border-zinc-700 bg-zinc-950/80 text-sm text-zinc-100 outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
                />
                <button
                  type="button"
                  onClick={() => setShowPassword(prev => !prev)}
                  className="absolute end-3 top-1/2 -translate-y-1/2 text-zinc-500 hover:text-zinc-300 cursor-pointer"
                >
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
              <p className="text-[11px] text-zinc-400">
                {getTranslation(lang, 'auth.resetPassword.strengthHint')}
              </p>
            </div>

            <div className="space-y-1.5">
              <label className="block text-xs font-semibold text-zinc-300 text-start">
                {getTranslation(lang, 'auth.resetPassword.confirmPasswordLabel')}
              </label>
              <input
                type={showPassword ? 'text' : 'password'}
                required
                dir="ltr"
                autoComplete="new-password"
                value={confirmPassword}
                onChange={e => setConfirmPassword(toLatinDigits(e.target.value))}
                className="w-full h-11 px-3 rounded-xl border border-zinc-700 bg-zinc-950/80 text-sm text-zinc-100 outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
              />
            </div>

            <div className="flex items-center justify-between text-xs pt-1">
              <button
                type="button"
                disabled={isLoading || countdown > 0}
                onClick={() => requestResetOtp(true)}
                className="inline-flex items-center gap-1.5 font-semibold text-primary hover:text-primary/80 disabled:text-zinc-500 disabled:cursor-not-allowed cursor-pointer"
              >
                <RefreshCw size={13} />
                <span>
                  {countdown > 0
                    ? getTranslation(lang, 'auth.otp.resendIn').replace('{seconds}', formatLatinNumber(countdown))
                    : getTranslation(lang, 'auth.otp.resendBtn')}
                </span>
              </button>
              <button
                type="button"
                disabled={isLoading}
                onClick={() => {
                  setStep('email');
                  setErrorMessage('');
                  setInfoMessage('');
                }}
                className="text-zinc-400 hover:text-zinc-200 cursor-pointer"
              >
                {getTranslation(lang, 'auth.forgotPassword.changeEmailBtn')}
              </button>
            </div>

            <button
              type="submit"
              disabled={isLoading}
              className="w-full h-11 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground text-sm font-bold flex items-center justify-center gap-2 disabled:opacity-60 cursor-pointer"
            >
              {isLoading ? (
                <>
                  <Loader2 size={16} className="animate-spin" />
                  <span>{getTranslation(lang, 'auth.resetPassword.updating')}</span>
                </>
              ) : (
                <>
                  <CheckCircle2 size={16} />
                  <span>{getTranslation(lang, 'auth.resetPassword.submitBtn')}</span>
                </>
              )}
            </button>
          </form>
        )}
      </div>
    </div>
  );
}
