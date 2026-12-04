import React, { useEffect, useState } from 'react';
import {
  UserCog,
  KeyRound,
  Palette,
  Printer,
  Sparkles,
  Languages,
  Sun,
  Moon,
  Monitor,
  CheckCircle2,
  AlertTriangle,
  Eye,
  EyeOff,
  Loader2,
  Save,
  ShieldCheck,
} from '@/components/shared/icons';
import { toast } from 'sonner';
import { UserProfile } from '../../types/rbac';
import {
  useSettings,
  SUPPORTED_LANGUAGES,
  SupportedTheme,
} from '../../context/settings-context';
import { getTranslation } from '../../lib/i18n';
import {
  getTenantAuthHeaders,
  saveStoredJwtToken,
} from '../../lib/api-client';
import {
  PRACTICAL_MIN_PASSWORD_LENGTH,
  normalizePracticalPassword,
  resolveAuthErrorMessage,
} from '../../lib/authValidation';
import {
  KEYS,
  getStoredUsers,
  safeSet,
  saveStoredAuthSession,
  updateUserAccount,
} from '../../services/storageService';
import { resolveUserAvatar } from '../../services/avatarService';
import { queryClient } from '../../hooks/useUsersQuery';
import { getZiloxRealtimeConnectionId } from '../../context/ZiloxRealtimeContext';
import { Switch } from '../ui/switch';
import { RoleBadge } from '../ui/RoleBadge';
import { ProfileAvatarPicker } from './ProfileAvatarPicker';

type PersonalTabId = 'my_profile' | 'my_preferences';

interface PersonalAccountSettingsPanelProps {
  user: UserProfile;
  lang: 'ar' | 'en';
  unauthorizedSystemNotice?: boolean;
}

const INPUT_CLS =
  'w-full h-10 rounded-lg border border-border bg-background ps-3 pe-3 text-sm text-foreground font-medium focus:outline-none focus:ring-2 focus:ring-ring/30 focus:border-primary transition-colors';

export const PersonalAccountSettingsPanel: React.FC<PersonalAccountSettingsPanelProps> = ({
  user,
  lang,
  unauthorizedSystemNotice = false,
}) => {
  const isAr = lang === 'ar';
  const { settings, effectiveLanguage, updateSetting } = useSettings();

  const [activeTab, setActiveTab] = useState<PersonalTabId>('my_profile');
  const [fullName, setFullName] = useState<string>(user.fullName || '');
  const [isSavingProfile, setIsSavingProfile] = useState(false);
  const [profileError, setProfileError] = useState<string | null>(null);
  const [isAvatarPickerOpen, setIsAvatarPickerOpen] = useState(false);

  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showCurrentPw, setShowCurrentPw] = useState(false);
  const [showNewPw, setShowNewPw] = useState(false);
  const [showConfirmPw, setShowConfirmPw] = useState(false);
  const [isChangingPassword, setIsChangingPassword] = useState(false);
  const [passwordError, setPasswordError] = useState<string | null>(null);
  const [passwordSuccessMsg, setPasswordSuccessMsg] = useState<string | null>(null);

  useEffect(() => {
    setFullName(user.fullName || '');
  }, [user.fullName, user.id]);

  const hasDesktopPrinterBridge =
    typeof window !== 'undefined' && Boolean((window as unknown as { posPrinterBridge?: unknown }).posPrinterBridge);

  const handleSaveProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    setProfileError(null);

    const trimmedName = fullName.trim();
    if (!trimmedName) {
      setProfileError(resolveAuthErrorMessage('ERR_FULLNAME_REQUIRED', lang));
      return;
    }

    setIsSavingProfile(true);
    try {
      const res = await fetch('/api/auth/me', {
        method: 'PUT',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json',
        },
        body: JSON.stringify({ fullName: trimmedName }),
      });

      const data = await res.json().catch(() => null);
      if (!res.ok) {
        const msg = resolveAuthErrorMessage(data, lang);
        setProfileError(msg);
        toast.error(msg);
        return;
      }

      const nextUser: UserProfile = {
        ...user,
        fullName: data?.user?.fullName || trimmedName,
        avatarUrl: data?.user?.avatarUrl ?? user.avatarUrl,
      };
      safeSet(KEYS.AUTH_SESSION, nextUser);
      saveStoredAuthSession(nextUser);

      const storedUsers = getStoredUsers();
      const existing = storedUsers.find((u) => u.id === user.id);
      if (existing) {
        updateUserAccount({
          ...existing,
          fullName: nextUser.fullName,
          avatarUrl: nextUser.avatarUrl,
        });
      }

      window.dispatchEvent(new CustomEvent('zilox_auth_changed'));
      window.dispatchEvent(
        new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser'] } })
      );
      await queryClient.invalidateQueries({ queryKey: ['currentUser'] });

      toast.success(getTranslation(lang, 'mySettings.profileSaved'));
    } catch {
      const networkMsg = resolveAuthErrorMessage('ERR_NETWORK', lang);
      setProfileError(networkMsg);
      toast.error(networkMsg);
    } finally {
      setIsSavingProfile(false);
    }
  };

  const handleChangePassword = async (e: React.FormEvent) => {
    e.preventDefault();
    setPasswordError(null);
    setPasswordSuccessMsg(null);

    const cleanCurrent = normalizePracticalPassword(currentPassword);
    const cleanNew = normalizePracticalPassword(newPassword);
    const cleanConfirm = normalizePracticalPassword(confirmPassword);

    if (!cleanCurrent) {
      setPasswordError(resolveAuthErrorMessage('ERR_CURRENT_PASSWORD_REQUIRED', lang));
      return;
    }

    if (cleanNew.length < PRACTICAL_MIN_PASSWORD_LENGTH) {
      setPasswordError(
        resolveAuthErrorMessage(
          { errorCode: 'ERR_PASSWORD_TOO_SHORT', details: { minLength: PRACTICAL_MIN_PASSWORD_LENGTH } },
          lang
        )
      );
      return;
    }

    if (cleanNew !== cleanConfirm) {
      setPasswordError(resolveAuthErrorMessage('ERR_PASSWORD_MISMATCH', lang));
      return;
    }

    if (cleanNew === cleanCurrent) {
      setPasswordError(resolveAuthErrorMessage('ERR_PASSWORD_SAME_AS_CURRENT', lang));
      return;
    }

    setIsChangingPassword(true);
    try {
      const signalRConnectionId = getZiloxRealtimeConnectionId();
      const res = await fetch('/api/auth/change-password', {
        method: 'POST',
        headers: {
          ...getTenantAuthHeaders(),
          'Content-Type': 'application/json',
          ...(signalRConnectionId ? { 'X-SignalR-Connection-Id': signalRConnectionId } : {}),
        },
        body: JSON.stringify({
          currentPassword: cleanCurrent,
          newPassword: cleanNew,
        }),
      });

      const data = await res.json().catch(() => null);
      if (!res.ok) {
        const msg = resolveAuthErrorMessage(data, lang);
        setPasswordError(msg);
        toast.error(msg);
        return;
      }

      if (typeof data?.token === 'string' && data.token) {
        saveStoredJwtToken(data.token);
      }

      const refreshedUser: UserProfile = {
        ...user,
        ...(data?.user || {}),
      };
      safeSet(KEYS.AUTH_SESSION, refreshedUser);
      saveStoredAuthSession(refreshedUser);

      window.dispatchEvent(new CustomEvent('zilox_auth_changed'));
      window.dispatchEvent(
        new CustomEvent('zilox_query_invalidate', { detail: { queryKey: ['currentUser'] } })
      );
      await queryClient.invalidateQueries({ queryKey: ['currentUser'] });

      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
      const successText = getTranslation(lang, 'mySettings.passwordSaved');
      setPasswordSuccessMsg(successText);
      toast.success(successText);
    } catch {
      const networkMsg = resolveAuthErrorMessage('ERR_NETWORK', lang);
      setPasswordError(networkMsg);
      toast.error(networkMsg);
    } finally {
      setIsChangingPassword(false);
    }
  };

  const handleTestPrinter = () => {
    const bridge = (window as unknown as { posPrinterBridge?: { testPrint?: () => void } }).posPrinterBridge;
    if (bridge && typeof bridge.testPrint === 'function') {
      bridge.testPrint();
      toast.success(getTranslation(lang, 'mySettings.printerTestDispatched'));
      return;
    }
    if (typeof window !== 'undefined' && typeof window.print === 'function') {
      window.print();
    }
  };

  const currentAvatar = resolveUserAvatar(user);

  return (
    <div className="max-w-4xl mx-auto w-full pb-16 space-y-5">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3 pb-4 border-b border-border">
        <div className="flex items-center gap-3">
          <div className="w-9 h-9 rounded-xl bg-primary/10 text-primary flex items-center justify-center">
            <UserCog className="w-5 h-5" />
          </div>
          <div>
            <h2 className="text-lg font-bold text-foreground m-0 leading-tight">
              {getTranslation(lang, 'mySettings.title')}
            </h2>
            <p className="text-xs text-muted-foreground mt-0.5">
              {getTranslation(lang, 'mySettings.subtitle')}
            </p>
          </div>
        </div>
        <RoleBadge role={user.role} isAr={isAr} />
      </div>

      {/* Unauthorized Company Settings Redirect Notice */}
      {unauthorizedSystemNotice && (
        <div className="flex items-start gap-3 p-3.5 rounded-xl border border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-300 text-xs font-medium">
          <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
          <span>{getTranslation(lang, 'mySettings.unauthorizedSystemRedirect')}</span>
        </div>
      )}

      {/* Personal Tabs Bar */}
      <div className="flex gap-1 border-b border-border overflow-x-auto">
        <button
          type="button"
          onClick={() => setActiveTab('my_profile')}
          className={`flex items-center gap-2 px-4 py-2.5 text-sm font-medium whitespace-nowrap transition-colors border-b-2 -mb-px focus:outline-none cursor-pointer ${
            activeTab === 'my_profile'
              ? 'border-primary text-primary font-semibold'
              : 'border-transparent text-muted-foreground hover:text-foreground'
          }`}
        >
          <ShieldCheck className="w-4 h-4" />
          <span>{getTranslation(lang, 'mySettings.profileTab')}</span>
        </button>

        <button
          type="button"
          onClick={() => setActiveTab('my_preferences')}
          className={`flex items-center gap-2 px-4 py-2.5 text-sm font-medium whitespace-nowrap transition-colors border-b-2 -mb-px focus:outline-none cursor-pointer ${
            activeTab === 'my_preferences'
              ? 'border-primary text-primary font-semibold'
              : 'border-transparent text-muted-foreground hover:text-foreground'
          }`}
        >
          <Palette className="w-4 h-4" />
          <span>{getTranslation(lang, 'mySettings.preferencesTab')}</span>
        </button>
      </div>

      {/* TAB 1: Profile & Password */}
      {activeTab === 'my_profile' && (
        <div className="space-y-5">
          {/* Card 1: Personal Info & Avatar */}
          <form
            onSubmit={handleSaveProfile}
            className="bg-card rounded-xl border border-border shadow-sm overflow-hidden"
          >
            <div className="flex items-center gap-2.5 px-5 py-3.5 border-b border-border">
              <Sparkles className="w-4 h-4 text-primary" />
              <h3 className="text-sm font-semibold text-foreground m-0">
                {getTranslation(lang, 'mySettings.identitySectionTitle')}
              </h3>
            </div>

            <div className="p-5 space-y-5">
              {/* Avatar Row */}
              <div className="flex items-center justify-between flex-wrap gap-4 p-4 rounded-xl border border-border bg-muted/30">
                <div className="flex items-center gap-3.5">
                  <div className="w-16 h-16 rounded-2xl overflow-hidden border border-border bg-muted/50 flex items-center justify-center shrink-0">
                    <img
                      src={currentAvatar}
                      alt={user.fullName || user.username}
                      className="w-full h-full object-cover"
                    />
                  </div>
                  <div>
                    <p className="text-sm font-semibold text-foreground">{user.fullName || user.username}</p>
                    <p className="text-xs text-muted-foreground mt-0.5 font-mono" dir="ltr">
                      {user.username}
                    </p>
                  </div>
                </div>
                <button
                  type="button"
                  onClick={() => setIsAvatarPickerOpen(true)}
                  className="inline-flex items-center gap-2 h-9 px-4 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors cursor-pointer"
                >
                  <Sparkles className="w-3.5 h-3.5 text-primary" />
                  <span>{getTranslation(lang, 'mySettings.changeAvatar')}</span>
                </button>
              </div>

              {profileError && (
                <div className="p-3 rounded-lg border border-destructive/30 bg-destructive/10 text-destructive text-xs font-medium">
                  {profileError}
                </div>
              )}

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                    {getTranslation(lang, 'mySettings.fullNameLabel')}
                  </label>
                  <input
                    type="text"
                    className={INPUT_CLS}
                    value={fullName}
                    onChange={(e) => setFullName(e.target.value)}
                    maxLength={150}
                    placeholder={getTranslation(lang, 'mySettings.fullNamePlaceholder')}
                  />
                </div>
                <div>
                  <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                    {getTranslation(lang, 'mySettings.branchLabel')}
                  </label>
                  <input
                    type="text"
                    className={`${INPUT_CLS} bg-muted/50 text-muted-foreground cursor-not-allowed`}
                    value={user.branchName || (isAr ? 'الفرع المعيّن' : 'Assigned Branch')}
                    readOnly
                    disabled
                  />
                </div>
              </div>

              <div className="flex justify-end pt-1">
                <button
                  type="submit"
                  disabled={isSavingProfile}
                  className="inline-flex items-center gap-2 h-9 px-5 rounded-lg bg-primary text-primary-foreground text-xs font-semibold hover:bg-primary/90 disabled:opacity-60 transition-colors cursor-pointer"
                >
                  {isSavingProfile ? (
                    <Loader2 className="w-3.5 h-3.5 animate-spin" />
                  ) : (
                    <Save className="w-3.5 h-3.5" />
                  )}
                  <span>{getTranslation(lang, 'mySettings.saveProfileBtn')}</span>
                </button>
              </div>
            </div>
          </form>

          {/* Card 2: Change Own Password */}
          <form
            onSubmit={handleChangePassword}
            className="bg-card rounded-xl border border-border shadow-sm overflow-hidden"
          >
            <div className="flex items-center gap-2.5 px-5 py-3.5 border-b border-border">
              <KeyRound className="w-4 h-4 text-primary" />
              <h3 className="text-sm font-semibold text-foreground m-0">
                {getTranslation(lang, 'mySettings.passwordSectionTitle')}
              </h3>
            </div>

            <div className="p-5 space-y-4">
              <p className="text-xs text-muted-foreground m-0">
                {getTranslation(lang, 'mySettings.passwordSectionDesc')}
              </p>

              {passwordError && (
                <div className="p-3 rounded-lg border border-destructive/30 bg-destructive/10 text-destructive text-xs font-medium">
                  {passwordError}
                </div>
              )}

              {passwordSuccessMsg && (
                <div className="flex items-center gap-2 p-3 rounded-lg border border-emerald-500/30 bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 text-xs font-medium">
                  <CheckCircle2 className="w-4 h-4 shrink-0" />
                  <span>{passwordSuccessMsg}</span>
                </div>
              )}

              <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                <div>
                  <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                    {getTranslation(lang, 'mySettings.currentPasswordLabel')}
                  </label>
                  <div className="relative">
                    <input
                      type={showCurrentPw ? 'text' : 'password'}
                      className={`${INPUT_CLS} pe-9`}
                      value={currentPassword}
                      onChange={(e) => setCurrentPassword(e.target.value)}
                      autoComplete="current-password"
                    />
                    <button
                      type="button"
                      onClick={() => setShowCurrentPw((v) => !v)}
                      className="absolute inset-y-0 end-2.5 flex items-center text-muted-foreground hover:text-foreground cursor-pointer"
                      aria-label="Toggle current password visibility"
                    >
                      {showCurrentPw ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
                    </button>
                  </div>
                </div>

                <div>
                  <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                    {getTranslation(lang, 'mySettings.newPasswordLabel')}
                  </label>
                  <div className="relative">
                    <input
                      type={showNewPw ? 'text' : 'password'}
                      className={`${INPUT_CLS} pe-9`}
                      value={newPassword}
                      onChange={(e) => setNewPassword(e.target.value)}
                      autoComplete="new-password"
                    />
                    <button
                      type="button"
                      onClick={() => setShowNewPw((v) => !v)}
                      className="absolute inset-y-0 end-2.5 flex items-center text-muted-foreground hover:text-foreground cursor-pointer"
                      aria-label="Toggle new password visibility"
                    >
                      {showNewPw ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
                    </button>
                  </div>
                </div>

                <div>
                  <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                    {getTranslation(lang, 'mySettings.confirmPasswordLabel')}
                  </label>
                  <div className="relative">
                    <input
                      type={showConfirmPw ? 'text' : 'password'}
                      className={`${INPUT_CLS} pe-9`}
                      value={confirmPassword}
                      onChange={(e) => setConfirmPassword(e.target.value)}
                      autoComplete="new-password"
                    />
                    <button
                      type="button"
                      onClick={() => setShowConfirmPw((v) => !v)}
                      className="absolute inset-y-0 end-2.5 flex items-center text-muted-foreground hover:text-foreground cursor-pointer"
                      aria-label="Toggle confirm password visibility"
                    >
                      {showConfirmPw ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
                    </button>
                  </div>
                </div>
              </div>

              <div className="flex justify-end pt-1">
                <button
                  type="submit"
                  disabled={isChangingPassword}
                  className="inline-flex items-center gap-2 h-9 px-5 rounded-lg bg-primary text-primary-foreground text-xs font-semibold hover:bg-primary/90 disabled:opacity-60 transition-colors cursor-pointer"
                >
                  {isChangingPassword ? (
                    <Loader2 className="w-3.5 h-3.5 animate-spin" />
                  ) : (
                    <KeyRound className="w-3.5 h-3.5" />
                  )}
                  <span>{getTranslation(lang, 'mySettings.changePasswordBtn')}</span>
                </button>
              </div>
            </div>
          </form>
        </div>
      )}

      {/* TAB 2: Appearance, Language & Local Thermal Printer */}
      {activeTab === 'my_preferences' && (
        <div className="space-y-5">
          {/* Card 1: Language & Theme */}
          <div className="bg-card rounded-xl border border-border shadow-sm overflow-hidden">
            <div className="flex items-center gap-2.5 px-5 py-3.5 border-b border-border">
              <Palette className="w-4 h-4 text-primary" />
              <h3 className="text-sm font-semibold text-foreground m-0">
                {getTranslation(lang, 'mySettings.appearanceSectionTitle')}
              </h3>
            </div>

            <div className="p-5 grid grid-cols-1 md:grid-cols-2 gap-4">
              <div>
                <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                  {getTranslation(lang, 'mySettings.languageLabel')}
                </label>
                <div className="flex items-center gap-2">
                  <Languages className="w-4 h-4 text-muted-foreground shrink-0" />
                  <select
                    className={INPUT_CLS}
                    value={effectiveLanguage}
                    onChange={(e) => updateSetting('language', e.target.value)}
                  >
                    {SUPPORTED_LANGUAGES.map((langItem) => (
                      <option key={langItem.code} value={langItem.code}>
                        {langItem.nativeName} ({langItem.englishName})
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <div>
                <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                  {getTranslation(lang, 'mySettings.themeLabel')}
                </label>
                <div className="flex gap-2">
                  {(
                    [
                      {
                        val: 'light',
                        icon: <Sun className="w-3.5 h-3.5" />,
                        label: getTranslation(lang, 'mySettings.themeLight'),
                      },
                      {
                        val: 'dark',
                        icon: <Moon className="w-3.5 h-3.5" />,
                        label: getTranslation(lang, 'mySettings.themeDark'),
                      },
                      {
                        val: 'system',
                        icon: <Monitor className="w-3.5 h-3.5" />,
                        label: getTranslation(lang, 'mySettings.themeSystem'),
                      },
                    ] as const
                  ).map((item) => (
                    <button
                      key={item.val}
                      type="button"
                      onClick={() => updateSetting('theme', item.val as SupportedTheme)}
                      className={`flex-1 flex items-center justify-center gap-1.5 h-10 rounded-lg text-xs font-semibold border transition-all cursor-pointer ${
                        settings.theme === item.val
                          ? 'border-primary bg-primary/10 text-primary'
                          : 'border-border bg-background text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {item.icon}
                      <span>{item.label}</span>
                    </button>
                  ))}
                </div>
              </div>
            </div>
          </div>

          {/* Card 2: Local Device Thermal Printer Preference */}
          <div className="bg-card rounded-xl border border-border shadow-sm overflow-hidden">
            <div className="flex items-center justify-between gap-2.5 px-5 py-3.5 border-b border-border">
              <div className="flex items-center gap-2.5">
                <Printer className="w-4 h-4 text-primary" />
                <h3 className="text-sm font-semibold text-foreground m-0">
                  {getTranslation(lang, 'mySettings.printerSectionTitle')}
                </h3>
              </div>
              <span className="text-[11px] font-semibold px-2.5 py-0.5 rounded-full bg-muted text-muted-foreground border border-border">
                {hasDesktopPrinterBridge
                  ? getTranslation(lang, 'mySettings.desktopBridgeReady')
                  : getTranslation(lang, 'mySettings.browserPrintOnly')}
              </span>
            </div>

            <div className="p-5 space-y-4">
              <p className="text-xs text-muted-foreground m-0">
                {getTranslation(lang, 'mySettings.printerSectionDesc')}
              </p>

              <div>
                <label className="block text-xs font-semibold text-muted-foreground mb-1.5">
                  {getTranslation(lang, 'mySettings.paperWidthLabel')}
                </label>
                <div className="flex gap-2 max-w-sm">
                  {(['80mm', '58mm'] as const).map((w) => (
                    <button
                      key={w}
                      type="button"
                      onClick={() => updateSetting('paperWidth', w)}
                      className={`flex-1 h-10 rounded-lg border text-sm font-semibold transition-all cursor-pointer ${
                        settings.paperWidth === w
                          ? 'border-primary bg-primary/10 text-primary'
                          : 'border-border bg-background text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {w}
                    </button>
                  ))}
                </div>
              </div>

              <div className="flex items-center justify-between gap-4 py-3 border-t border-border/60">
                <div>
                  <p className="text-sm font-medium text-foreground m-0">
                    {getTranslation(lang, 'mySettings.autoPrintLabel')}
                  </p>
                  <p className="text-xs text-muted-foreground mt-0.5 m-0">
                    {getTranslation(lang, 'mySettings.autoPrintDesc')}
                  </p>
                </div>
                <Switch
                  checked={Boolean(settings.autoPrintReceipt)}
                  onCheckedChange={(checked) => updateSetting('autoPrintReceipt', checked)}
                />
              </div>

              <div className="flex justify-end pt-1">
                <button
                  type="button"
                  onClick={handleTestPrinter}
                  className="inline-flex items-center gap-2 h-9 px-4 rounded-lg border border-border bg-background hover:bg-muted text-xs font-semibold text-foreground transition-colors cursor-pointer"
                >
                  <Printer className="w-3.5 h-3.5 text-primary" />
                  <span>{getTranslation(lang, 'mySettings.testPrintBtn')}</span>
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Avatar Picker Dialog */}
      <ProfileAvatarPicker
        isOpen={isAvatarPickerOpen}
        onClose={() => setIsAvatarPickerOpen(false)}
        currentUser={user}
        showToast={(msg) => toast.success(msg)}
      />
    </div>
  );
};

export default PersonalAccountSettingsPanel;
