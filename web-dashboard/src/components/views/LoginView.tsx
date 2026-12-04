import React, { useState } from 'react';
import { 
  Lock, 
  User, 
  ArrowLeft, 
  LogIn, 
  AlertCircle, 
  Eye, 
  EyeOff,
  ShieldCheck,
  HelpCircle,
  X,
  Calculator,
  Sparkles
} from '@/components/shared/icons';
import { UserAccount, UserProfile, PermissionKey, buildUserProfileFromAccount } from '../../types/rbac';
import { getStoredUsers, getAllStoredUsersMaster } from '../../services/storageService';
import { getStoredTenants, createDefaultFeaturesForPreset, isLocalOnlyTenant, syncLocalTenantToServer } from '../../services/tenantService';
import { getRoleDefaultNav } from '../../auth/login-handler';
import { saveStoredJwtToken } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { toLatinDigits } from '../../lib/formatters';
import { normalizePracticalPassword, resolveAuthErrorMessage } from '../../lib/authValidation';
import { toast } from 'sonner';
import OtpVerificationPanel from '../auth/OtpVerificationPanel';
import ForgotPasswordDialog from '../auth/ForgotPasswordDialog';

/**
 * For "admin@slug" whose company exists only in this browser, registers that company on the
 * server with the typed credentials. Only the company admin can do this, and only when the
 * password matches the locally stored one.
 */
async function syncLocalTenantForLogin(
  identifier: string,
  password: string
): Promise<{ attempted: boolean; ok?: boolean; errorCode?: string; message?: string }> {
  const [userPrefix, slug] = identifier.split('@').map(part => (part || '').trim().toLowerCase());
  if (!userPrefix || !slug) return { attempted: false };

  const tenant = getStoredTenants().find(t => t.slug.toLowerCase() === slug);
  if (!tenant || !tenant.isActive || !isLocalOnlyTenant(tenant)) return { attempted: false };

  const adminUsername = (tenant.adminUsername || '').toLowerCase().trim();
  const adminPrefix = adminUsername.includes('@') ? adminUsername.split('@')[0] : adminUsername;
  if (adminPrefix !== userPrefix) return { attempted: false };

  const localAccount = getAllStoredUsersMaster().find(u => {
    const uname = u.username.toLowerCase().trim();
    const uSlug = (u.tenantSlug || (uname.includes('@') ? uname.split('@')[1] : '')).toLowerCase();
    const uPrefix = uname.includes('@') ? uname.split('@')[0] : uname;
    return uSlug === slug && uPrefix === userPrefix;
  });
  const storedPassword = localAccount?.password || '';
  if (storedPassword && storedPassword !== password) return { attempted: false };

  const result = await syncLocalTenantToServer(tenant, userPrefix, password);
  return { attempted: true, ...result };
}

interface LoginViewProps {
  onLoginSuccess: (profile: UserProfile, account: UserAccount) => void;
  lang: 'ar' | 'en';
  onNavigateToHome?: () => void;
}

export default function LoginView({ 
  onLoginSuccess, 
  lang,
  onNavigateToHome
}: LoginViewProps) {
  const isAr = lang === 'ar';
  const users = getStoredUsers();
  const tenants = getStoredTenants();

  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [errorMessage, setErrorMessage] = useState('');
  const [isLoading, setIsLoading] = useState(false);
  const [showSupportModal, setShowSupportModal] = useState(false);
  const [showForgotModal, setShowForgotModal] = useState(false);
  const [requiresPasswordChange, setRequiresPasswordChange] = useState(false);
  const [resetIdentifier, setResetIdentifier] = useState('');
  const [resetSecretUsed, setResetSecretUsed] = useState('');
  const [newSelfPassword, setNewSelfPassword] = useState('');
  const [confirmSelfPassword, setConfirmSelfPassword] = useState('');
  const [pendingVerificationEmail, setPendingVerificationEmail] = useState<string | null>(null);
  const [verificationCooldownSeconds, setVerificationCooldownSeconds] = useState(60);
  const [verificationInitialErrorCode, setVerificationInitialErrorCode] = useState<string | undefined>(undefined);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage('');
    setIsLoading(true);

    const cleanUser = toLatinDigits(username).trim().toLowerCase();
    const cleanPassword = normalizePracticalPassword(password);

    if (!cleanUser) {
      setIsLoading(false);
      setErrorMessage(getTranslation(lang, 'auth.errors.ERR_AUTH_IDENTIFIER_REQUIRED'));
      return;
    }

    if (!cleanPassword) {
      setIsLoading(false);
      setErrorMessage(getTranslation(lang, 'auth.errors.ERR_AUTH_PASSWORD_REQUIRED'));
      return;
    }

    // 1. Try Backend Authentication API First
    try {
      const postLogin = () => fetch('/api/auth/login', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ identifier: cleanUser, password: cleanPassword })
      });

      let apiRes = await postLogin();
      let tenantSyncFailed = false;

      // The server does not know this account: if its company exists only in this browser,
      // register the company on the server with the same credentials, then log in again.
      if (apiRes.status === 401) {
        const sync = await syncLocalTenantForLogin(cleanUser, password);
        if (sync.attempted && sync.ok) {
          apiRes = await postLogin();
          toast.success(isAr
            ? 'تمت مزامنة منشأتك مع الخادم، وأصبحت بياناتها تُحفظ على الخادم.'
            : 'Your company is now synced to the server.');
        } else if (sync.attempted) {
          tenantSyncFailed = true;
          const locale = isAr ? 'ar' : 'en';
          const codeKey = sync.errorCode ? `errors.ERR.AUTH.${sync.errorCode}` : '';
          const translatedReason = codeKey ? getTranslation(locale, codeKey) : '';
          const reason =
            (translatedReason && translatedReason !== codeKey ? translatedReason : '') ||
            sync.message ||
            sync.errorCode ||
            getTranslation(locale, 'errors.ERR.COMMON.ERR_UNKNOWN');
          toast.error(
            getTranslation(locale, 'errors.ERR.AUTH.ERR_TENANT_SYNC_FAILED').replace('{reason}', reason),
            { duration: 12000 }
          );
        }
      }

      if (apiRes.ok) {
        const data = await apiRes.json();
        if (data && data.user) {
          if (data.token) {
            saveStoredJwtToken(data.token);
          }
          setIsLoading(false);
          const resolvedPermissions = Array.isArray(data.user.permissions)
            ? data.user.permissions
            : (Array.isArray(data.user.permissionsList) ? data.user.permissionsList : []);
          const serverProfile: UserProfile = {
            ...data.user,
            permissions: resolvedPermissions,
            ...(data.token ? { token: data.token } : {}),
            defaultRoute: getRoleDefaultNav(data.user.role)
          };
          onLoginSuccess(serverProfile, data.user);
          return;
        }
      } else {
        const err = await apiRes.json().catch(() => ({}));
        if ((err?.requiresEmailVerification || err?.errorCode === 'ERR_EMAIL_NOT_VERIFIED') && err?.email) {
          const targetEmail = toLatinDigits(String(err.email)).trim();
          let cooldown = 60;
          let initErrCode: string | undefined;
          try {
            const otpRes = await fetch('/api/auth/send-verification-code', {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify({ email: targetEmail })
            });
            const otpData = await otpRes.json().catch(() => null);
            if (!otpRes.ok) {
              if (typeof otpData?.retryAfterSeconds === 'number' && otpData.retryAfterSeconds > 0) {
                cooldown = otpData.retryAfterSeconds;
              } else {
                cooldown = 0;
              }
              initErrCode = otpData?.errorCode;
            }
          } catch {
            cooldown = 0;
            initErrCode = 'ERR_NETWORK';
          }
          setIsLoading(false);
          setVerificationCooldownSeconds(cooldown);
          setVerificationInitialErrorCode(initErrCode);
          setPendingVerificationEmail(targetEmail);
          setErrorMessage('');
          return;
        }
        setIsLoading(false);
        if (err?.requiresPasswordChange || err?.errorCode === 'ERR_PASSWORD_CHANGE_REQUIRED') {
          setResetIdentifier(err?.identifier || cleanUser);
          setResetSecretUsed(cleanPassword);
          setRequiresPasswordChange(true);
          setErrorMessage('');
          return;
        }
        const fallbackCode = apiRes.status >= 500 ? 'ERR_INTERNAL_SERVER' : 'ERR_INVALID_CREDENTIALS';
        setErrorMessage(resolveAuthErrorMessage(err, lang, fallbackCode));
        return;
      }
    } catch {
      setIsLoading(false);
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
      return;
    }
  };

  const handleCompleteSelfPasswordReset = async (e: React.FormEvent) => {
    e.preventDefault();
    setErrorMessage('');
    const cleanNew = normalizePracticalPassword(newSelfPassword);
    const cleanConfirm = normalizePracticalPassword(confirmSelfPassword);
    if (cleanNew.length < 6) {
      setErrorMessage(resolveAuthErrorMessage({ errorCode: 'ERR_PASSWORD_TOO_SHORT', details: { minLength: 6 } }, lang));
      return;
    }
    if (cleanNew !== cleanConfirm) {
      setErrorMessage(getTranslation(lang, 'privacy.passwordMismatchError'));
      return;
    }

    setIsLoading(true);
    try {
      const res = await fetch('/api/v1/auth/complete-password-reset', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          identifier: resetIdentifier,
          resetCodeOrCurrentPassword: resetSecretUsed,
          newPassword: cleanNew
        })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok || !data?.user) {
        setErrorMessage(resolveAuthErrorMessage(data, lang, 'ERR_RESET_CODE_INVALID_OR_EXPIRED'));
        return;
      }
      if (data.token) {
        saveStoredJwtToken(data.token);
      }
      const resolvedPermissions = Array.isArray(data.user.permissions)
        ? data.user.permissions
        : (Array.isArray(data.user.permissionsList) ? data.user.permissionsList : []);
      const serverProfile: UserProfile = {
        ...data.user,
        permissions: resolvedPermissions,
        ...(data.token ? { token: data.token } : {}),
        defaultRoute: getRoleDefaultNav(data.user.role)
      };
      onLoginSuccess(serverProfile, data.user);
    } catch {
      setErrorMessage(getTranslation(lang, 'errors.ERR.COMMON.ERR_NETWORK'));
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div 
      className="min-h-screen flex items-center justify-center p-4 bg-zinc-950 text-zinc-100"
      style={{
        minHeight: '100vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        backgroundColor: '#09090b',
        padding: '1.5rem',
        direction: isAr ? 'rtl' : 'ltr',
        fontFamily: "'Thmanyah Sans', system-ui, sans-serif"
      }}
    >
      <div 
        className="w-full max-w-[440px] flex flex-col items-center"
        style={{ width: '100%', maxWidth: '440px' }}
      >
        {/* Main Card */}
        <div 
          className="w-full rounded-2xl border border-zinc-800/80 bg-zinc-900/85 backdrop-blur-md p-8 shadow-2xl space-y-6"
          style={{
            width: '100%',
            backgroundColor: 'rgba(24, 24, 27, 0.85)',
            border: '1px solid rgba(63, 63, 70, 0.5)',
            borderRadius: '1.25rem',
            padding: '2.25rem',
            boxShadow: '0 25px 50px -12px rgba(0, 0, 0, 0.8)',
            backdropFilter: 'blur(16px)'
          }}
        >
          {/* Header */}
          <div className="text-center space-y-2 mb-6" style={{ textAlign: 'center', marginBottom: '1.75rem' }}>
            <div 
              className="inline-flex items-center justify-center w-14 h-14 rounded-2xl bg-zinc-800/80 border border-zinc-700/60 shadow-inner mb-3"
              style={{
                display: 'inline-flex',
                alignItems: 'center',
                justifyContent: 'center',
                width: '56px',
                height: '56px',
                borderRadius: '16px',
                backgroundColor: 'rgba(39, 39, 42, 0.8)',
                border: '1px solid rgba(82, 82, 91, 0.5)',
                marginBottom: '1rem'
              }}
            >
              <ShieldCheck size={32} className="text-zinc-200" style={{ color: '#e4e4e7' }} />
            </div>
            
            <h1 
              className="text-2xl font-bold tracking-tight text-zinc-100"
              style={{ fontSize: '1.5rem', fontWeight: 800, color: '#f4f4f5', margin: 0 }}
            >
              Bontu Enterprise Suite
            </h1>
            
            <p 
              className="text-sm text-zinc-400 mt-1"
              style={{ color: '#a1a1aa', fontSize: '0.9rem', marginTop: '0.4rem', margin: 0 }}
            >
              {isAr ? 'أدخل بيانات حسابك للوصول إلى المنظومة' : 'Enter your credentials to access the system'}
            </p>
          </div>

          {/* Error Banner */}
          {errorMessage && (
            <div 
              className="rounded-xl border border-red-900/60 bg-red-950/40 p-3.5 text-sm text-red-300 flex items-center gap-3"
              style={{
                backgroundColor: 'rgba(69, 10, 10, 0.4)',
                border: '1px solid rgba(153, 27, 27, 0.5)',
                borderRadius: '0.75rem',
                padding: '0.75rem 1rem',
                marginBottom: '1.25rem',
                display: 'flex',
                alignItems: 'center',
                gap: '0.75rem',
                color: '#fca5a5',
                fontSize: '0.85rem'
              }}
            >
              <AlertCircle size={18} className="shrink-0 text-red-400" style={{ flexShrink: 0, color: '#f87171' }} />
              <span>{errorMessage}</span>
            </div>
          )}

          {/* Form */}
          {pendingVerificationEmail ? (
            <OtpVerificationPanel
              email={pendingVerificationEmail}
              lang={lang}
              initialCooldownSeconds={verificationCooldownSeconds}
              initialErrorCode={verificationInitialErrorCode}
              onVerified={({ token, user }) => {
                if (token) {
                  saveStoredJwtToken(token);
                }
                const resolvedPermissions = (Array.isArray(user.permissions)
                  ? user.permissions
                  : (Array.isArray((user as { permissionsList?: string[] }).permissionsList)
                    ? (user as { permissionsList: string[] }).permissionsList
                    : [])) as PermissionKey[];
                const serverProfile: UserProfile = {
                  ...user,
                  permissions: resolvedPermissions,
                  ...(token ? { token } : {}),
                  defaultRoute: getRoleDefaultNav(user.role)
                };
                onLoginSuccess(serverProfile, user as unknown as UserAccount);
              }}
              onBack={() => {
                setPendingVerificationEmail(null);
                setVerificationInitialErrorCode(undefined);
                setErrorMessage('');
              }}
            />
          ) : requiresPasswordChange ? (
            <form onSubmit={handleCompleteSelfPasswordReset} className="space-y-4" style={{ display: 'flex', flexDirection: 'column', gap: '1.1rem' }}>
              <div className="rounded-xl border border-amber-500/40 bg-amber-500/10 p-3 text-xs text-amber-200">
                {getTranslation(lang, 'privacy.mustChangePasswordNotice')}
              </div>
              <div className="space-y-1.5">
                <label className="block text-xs font-semibold text-zinc-300">
                  {getTranslation(lang, 'privacy.newPasswordLabel')}
                </label>
                <input
                  type="password"
                  dir="ltr"
                  required
                  value={newSelfPassword}
                  onChange={e => setNewSelfPassword(toLatinDigits(e.target.value))}
                  className="w-full h-11 px-3 rounded-xl border border-zinc-700 bg-zinc-950 text-zinc-100 text-sm"
                />
              </div>
              <div className="space-y-1.5">
                <label className="block text-xs font-semibold text-zinc-300">
                  {getTranslation(lang, 'privacy.confirmPasswordLabel')}
                </label>
                <input
                  type="password"
                  dir="ltr"
                  required
                  value={confirmSelfPassword}
                  onChange={e => setConfirmSelfPassword(toLatinDigits(e.target.value))}
                  className="w-full h-11 px-3 rounded-xl border border-zinc-700 bg-zinc-950 text-zinc-100 text-sm"
                />
              </div>
              <div className="flex gap-2">
                <button
                  type="button"
                  onClick={() => { setRequiresPasswordChange(false); setErrorMessage(''); }}
                  className="px-4 h-11 rounded-xl border border-zinc-700 text-zinc-300 text-xs font-bold cursor-pointer"
                >
                  {isAr ? 'رجوع' : 'Back'}
                </button>
                <button
                  type="submit"
                  disabled={isLoading}
                  className="flex-1 h-11 rounded-xl bg-blue-600 hover:bg-blue-700 text-white text-sm font-bold cursor-pointer"
                >
                  {getTranslation(lang, 'privacy.saveNewPasswordBtn')}
                </button>
              </div>
            </form>
          ) : (
          <form onSubmit={handleSubmit} className="space-y-4" style={{ display: 'flex', flexDirection: 'column', gap: '1.25rem' }}>
            {/* Field 1: Username or Email */}
            <div className="space-y-1.5">
              <label 
                className="block text-xs font-semibold text-zinc-300"
                style={{ display: 'block', fontSize: '0.82rem', fontWeight: 600, color: '#d4d4d8', marginBottom: '0.4rem' }}
              >
                {isAr ? 'اسم المستخدم' : 'Username'}
              </label>
              <div style={{ position: 'relative' }}>
                <input
                  type="text"
                  required
                  autoFocus
                  autoComplete="username"
                  value={username}
                  onChange={e => setUsername(e.target.value)}
                  placeholder={isAr ? 'username@company أو superadmin' : 'username@company or superadmin'}
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: isAr ? '0.78rem 2.85rem 0.78rem 1rem' : '0.78rem 1rem 0.78rem 2.85rem',
                    textAlign: isAr ? 'right' : 'left',
                    backgroundColor: 'rgba(9, 9, 11, 0.65)',
                    border: '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.92rem',
                    outline: 'none',
                    transition: 'all 0.15s'
                  }}
                  onFocus={e => e.currentTarget.style.borderColor = '#a1a1aa'}
                  onBlur={e => e.currentTarget.style.borderColor = 'rgba(63, 63, 70, 0.6)'}
                />
                <User 
                  size={18} 
                  style={{
                    position: 'absolute',
                    [isAr ? 'right' : 'left']: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    color: '#71717a',
                    pointerEvents: 'none'
                  }} 
                />
              </div>
            </div>

            {/* Field 2: Password */}
            <div className="space-y-1.5">
              <div 
                className="flex items-center justify-between"
                style={{ 
                  display: 'flex', 
                  alignItems: 'center', 
                  justifyContent: 'space-between', 
                  marginBottom: '0.4rem' 
                }}
              >
                <label 
                  className="block text-xs font-semibold text-zinc-300"
                  style={{ fontSize: '0.82rem', fontWeight: 600, color: '#d4d4d8', margin: 0 }}
                >
                  {isAr ? 'كلمة المرور' : 'Password'}
                </label>
                <button
                  type="button"
                  onClick={() => setShowForgotModal(true)}
                  className="text-xs text-zinc-400 hover:text-zinc-200 transition-colors"
                  style={{
                    background: 'none',
                    border: 'none',
                    padding: 0,
                    fontSize: '0.78rem',
                    color: '#a1a1aa',
                    cursor: 'pointer',
                    textDecoration: 'none'
                  }}
                >
                  {isAr ? 'نسيت كلمة المرور؟' : 'Forgot password?'}
                </button>
              </div>

              <div style={{ position: 'relative' }}>
                <input
                  type={showPassword ? 'text' : 'password'}
                  required
                  autoComplete="current-password"
                  value={password}
                  onChange={e => setPassword(e.target.value)}
                  placeholder="••••••••"
                  style={{
                    width: '100%',
                    boxSizing: 'border-box',
                    padding: isAr ? '0.78rem 2.85rem 0.78rem 2.85rem' : '0.78rem 2.85rem 0.78rem 2.85rem',
                    textAlign: isAr ? 'right' : 'left',
                    backgroundColor: 'rgba(9, 9, 11, 0.65)',
                    border: '1px solid rgba(63, 63, 70, 0.6)',
                    borderRadius: '0.75rem',
                    color: '#f4f4f5',
                    fontSize: '0.92rem',
                    outline: 'none',
                    transition: 'all 0.15s'
                  }}
                  onFocus={e => e.currentTarget.style.borderColor = '#a1a1aa'}
                  onBlur={e => e.currentTarget.style.borderColor = 'rgba(63, 63, 70, 0.6)'}
                />
                <Lock 
                  size={18} 
                  style={{
                    position: 'absolute',
                    [isAr ? 'right' : 'left']: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    color: '#71717a',
                    pointerEvents: 'none'
                  }} 
                />
                <button
                  type="button"
                  onClick={() => setShowPassword(!showPassword)}
                  style={{
                    position: 'absolute',
                    [isAr ? 'left' : 'right']: '12px',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    background: 'none',
                    border: 'none',
                    color: '#71717a',
                    cursor: 'pointer',
                    padding: '2px',
                    display: 'flex',
                    alignItems: 'center',
                    justifyContent: 'center'
                  }}
                  title={showPassword ? (isAr ? 'إخفاء كلمة المرور' : 'Hide password') : (isAr ? 'إظهار كلمة المرور' : 'Show password')}
                >
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
            </div>

            {/* Field 3: Submit Button with RTL Left-directed Arrow */}
            <button
              type="submit"
              disabled={isLoading}
              className="group relative w-full flex items-center justify-center gap-2 rounded-xl bg-primary hover:bg-primary/90 text-primary-foreground font-bold py-3 px-4 shadow-lg shadow-emerald-950/40 transition duration-150 disabled:opacity-60 disabled:cursor-not-allowed mt-2"
              style={{
                width: '100%',
                marginTop: '0.75rem',
                padding: '0.85rem 1rem',
                borderRadius: '0.75rem',
                border: 'none',
                fontSize: '0.95rem',
                fontWeight: 700,
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'center',
                gap: '0.5rem',
                cursor: isLoading ? 'not-allowed' : 'pointer',
                transition: 'all 0.15s'
              }}
            >
              {isAr ? (
                <ArrowLeft size={18} className="transition-transform group-hover:-translate-x-1" />
              ) : (
                <LogIn size={18} className="transition-transform group-hover:translate-x-1" />
              )}
              <span>
                {isLoading 
                  ? (isAr ? 'جاري التحقق من الحساب...' : 'Authenticating...') 
                  : (isAr ? 'تسجيل الدخول' : 'Sign In')}
              </span>
            </button>
          </form>
          )}

          {/* Clean Return Link (Optional) */}
          {onNavigateToHome && (
            <div style={{ textAlign: 'center', marginTop: '0.5rem' }}>
              <button
                type="button"
                onClick={onNavigateToHome}
                style={{
                  background: 'none',
                  border: 'none',
                  color: '#71717a',
                  fontSize: '0.8rem',
                  cursor: 'pointer',
                  padding: '4px',
                  display: 'inline-flex',
                  alignItems: 'center',
                  gap: '4px'
                }}
              >
                <span>{isAr ? 'العودة إلى الموقع التعريفي' : 'Return to main site'}</span>
              </button>
            </div>
          )}

          {/* Footer Assistance Link */}
          <div 
            className="pt-4 border-t border-zinc-800/80 text-center"
            style={{ 
              marginTop: '1.75rem', 
              paddingTop: '1.25rem', 
              borderTop: '1px solid rgba(63, 63, 70, 0.4)', 
              textAlign: 'center' 
            }}
          >
            <button
              type="button"
              onClick={() => setShowSupportModal(true)}
              className="text-xs text-zinc-400 hover:text-zinc-200 transition-colors inline-flex items-center gap-1.5"
              style={{
                background: 'none',
                border: 'none',
                color: '#a1a1aa',
                fontSize: '0.82rem',
                cursor: 'pointer',
                display: 'inline-flex',
                alignItems: 'center',
                gap: '0.4rem',
                padding: '0.25rem 0.5rem',
                borderRadius: '6px'
              }}
            >
              <HelpCircle size={15} style={{ color: '#71717a' }} />
              <span>
                {isAr 
                  ? 'تواجه صعوبة في تسجيل الدخول؟ تواصل مع مسؤول النظام' 
                  : 'Having trouble signing in? Contact system administrator'}
              </span>
            </button>
          </div>
        </div>
      </div>

      {/* Forgot / Reset Password OTP Dialog */}
      {showForgotModal && (
        <ForgotPasswordDialog
          isOpen={showForgotModal}
          lang={lang}
          initialEmail={username}
          onClose={() => setShowForgotModal(false)}
          onResetCompleted={resetEmail => {
            setUsername(resetEmail);
            setPassword('');
            setErrorMessage('');
          }}
        />
      )}

      {/* Support / Help Dialog */}
      {showSupportModal && (
        <div 
          style={{
            position: 'fixed',
            inset: 0,
            backgroundColor: 'rgba(0, 0, 0, 0.75)',
            backdropFilter: 'blur(6px)',
            zIndex: 99999,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            padding: '1rem',
            direction: isAr ? 'rtl' : 'ltr'
          }}
          onClick={() => {
            setShowSupportModal(false);
          }}
        >
          <div 
            style={{
              width: '100%',
              maxWidth: '420px',
              backgroundColor: '#18181b',
              border: '1px solid rgba(63, 63, 70, 0.7)',
              borderRadius: '1rem',
              padding: '1.5rem',
              boxShadow: '0 25px 50px -12px rgba(0, 0, 0, 0.9)',
              color: '#f4f4f5'
            }}
            onClick={e => e.stopPropagation()}
          >
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '1rem' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', fontWeight: 700, fontSize: '1rem' }}>
                <ShieldCheck size={20} color="#a1a1aa" />
                <span>
                  {isAr ? 'الدعم الفني ومسؤول النظام' : 'System Administration & Support'}
                </span>
              </div>
              <button
                type="button"
                onClick={() => {
                  setShowSupportModal(false);
                }}
                style={{
                  background: 'none',
                  border: 'none',
                  color: '#71717a',
                  cursor: 'pointer',
                  padding: '4px'
                }}
              >
                <X size={18} />
              </button>
            </div>

            <p style={{ color: '#d4d4d8', fontSize: '0.88rem', lineHeight: '1.6', margin: '0 0 1rem 0' }}>
              {isAr 
                ? 'في حال مواجهة أي صعوبة في الوصول أو نسيت بيانات الدخول الخاصة بك، يرجى التواصل مع المسؤول المباشر أو قسم تقنية المعلومات.'
                : 'If you have trouble signing in or forgot your credentials, please contact your system administrator.'}
            </p>

            <div style={{ 
              backgroundColor: 'rgba(9, 9, 11, 0.6)', 
              border: '1px solid rgba(63, 63, 70, 0.5)', 
              borderRadius: '0.75rem', 
              padding: '0.85rem', 
              fontSize: '0.82rem', 
              color: '#a1a1aa',
              display: 'flex',
              flexDirection: 'column',
              gap: '6px'
            }}>
              <div><strong>{isAr ? 'البريد التقني المعتمد:' : 'Support Email:'}</strong> support@bontu.app</div>
              <div><strong>{isAr ? 'الجهة المسؤولة:' : 'Department:'}</strong> {isAr ? 'إدارة تقنية المعلومات ومنصة Bontu' : 'IT & Bontu Platform Support'}</div>
            </div>

            <button
              type="button"
              onClick={() => {
                setShowSupportModal(false);
              }}
              style={{
                width: '100%',
                marginTop: '1.25rem',
                padding: '0.65rem',
                borderRadius: '0.5rem',
                border: '1px solid rgba(63, 63, 70, 0.7)',
                backgroundColor: 'rgba(39, 39, 42, 0.8)',
                color: '#f4f4f5',
                fontSize: '0.88rem',
                fontWeight: 600,
                cursor: 'pointer'
              }}
            >
              {isAr ? 'إغلاق' : 'Close'}
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
