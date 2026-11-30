import React, { useState, useEffect } from 'react';
import { UserPlus, AlertTriangle, Eye, EyeOff, Loader2 } from 'lucide-react';
import { UserProfile, UserRole, UserAccount } from '../../types/rbac';
import { Warehouse } from '../../types/warehouse';
import { createUserAccount } from '../../services/storageService';
import { getRoleDefaultAvatar } from '../../services/avatarService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { DialogPortal, DialogOverlay, DialogContent } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import {
  Select,
  SelectTrigger,
  SelectValue,
  SelectContent,
  SelectItem
} from '../ui/select';

export function resolveStaffErrorMessage(errorCodeOrMsg: unknown, lang: 'ar' | 'en'): string {
  const code = String(
    (errorCodeOrMsg as { errorCode?: string; message?: string })?.errorCode ||
    (errorCodeOrMsg as { message?: string })?.message ||
    errorCodeOrMsg ||
    'ERR_STAFF_CREATE_FAILED'
  ).trim();

  const keys = [
    `errors.ERR.STAFF.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.COMMON.${code}`
  ];
  for (const key of keys) {
    const translated = getTranslation(lang, key, '');
    if (translated) return translated;
  }
  return getTranslation(lang, 'errors.ERR.STAFF.ERR_STAFF_CREATE_FAILED');
}

export interface CreateStaffModalProps {
  isOpen: boolean;
  onClose: () => void;
  currentUser: UserProfile;
  warehouses: Warehouse[];
  existingUsers: UserAccount[];
  lang: 'ar' | 'en';
  onUserCreated: (user: UserAccount) => void | Promise<void>;
  onError?: (message: string) => void;
}

export default function CreateStaffModal({
  isOpen,
  onClose,
  currentUser,
  warehouses,
  existingUsers,
  lang,
  onUserCreated,
  onError
}: CreateStaffModalProps) {
  const t = (key: string) => getTranslation(lang, `staffManagement.${key}`);

  const [newFullName, setNewFullName] = useState('');
  const [newUsername, setNewUsername] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [newRole, setNewRole] = useState<UserRole>('Cashier');
  const [newBranchId, setNewBranchId] = useState<string>(() => {
    return warehouses[0]?.id || 'WH-01';
  });
  const [newPhone, setNewPhone] = useState('');
  const [newEmail, setNewEmail] = useState('');
  const [newNotes, setNewNotes] = useState('');
  const [formError, setFormError] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);
  // Prevent browser password manager (Keychain / Chrome) from aggressively hijacking username input on mount
  const [isUsernameReadOnly, setIsUsernameReadOnly] = useState(true);

  useEffect(() => {
    if (!warehouses || warehouses.length === 0) return;
    setNewBranchId(prev => {
      if (prev === 'ALL') return prev;
      const matched = warehouses.find(
        w => w.id === prev || (w.code || '').toLowerCase() === prev.toLowerCase()
      );
      return matched ? matched.id : warehouses[0].id;
    });
  }, [warehouses]);

  if (!isOpen) return null;

  const resetForm = () => {
    setNewFullName('');
    setNewUsername('');
    setNewPassword('');
    setShowPassword(false);
    setNewRole('Cashier');
    setNewBranchId(warehouses[0]?.id || 'WH-01');
    setNewPhone('');
    setNewEmail('');
    setNewNotes('');
    setFormError('');
    setIsUsernameReadOnly(true);
  };

  const handleClose = () => {
    if (isSubmitting) return;
    resetForm();
    onClose();
  };

  const showValidationError = (code: string) => {
    const msg = resolveStaffErrorMessage(code, lang);
    setFormError(msg);
    onError?.(msg);
  };

  const handleCreateUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    setFormError('');

    if (newRole === 'SuperAdmin' || newRole === 'PlatformSuperAdmin') {
      showValidationError('ERR_FORBIDDEN_ROLE_ASSIGNMENT');
      return;
    }

    const cleanFullName = newFullName.trim();
    const rawUsername = newUsername.trim().toLowerCase();
    const cleanUsername = rawUsername.replace(/[^a-z0-9_.]/g, '');
    const cleanPassword = newPassword.trim();

    if (!cleanFullName) {
      showValidationError('ERR_STAFF_NAME_REQUIRED');
      return;
    }

    if (!cleanUsername) {
      showValidationError('ERR_STAFF_USERNAME_REQUIRED');
      return;
    }

    if (cleanUsername.length < 2 || cleanUsername.length > 50) {
      showValidationError('ERR_STAFF_USERNAME_INVALID');
      return;
    }

    if (!cleanPassword) {
      showValidationError('ERR_STAFF_PASSWORD_REQUIRED');
      return;
    }

    if (cleanPassword.length < 6) {
      showValidationError('ERR_STAFF_PASSWORD_TOO_SHORT');
      return;
    }

    const cleanedPhone = newPhone.trim();
    if (cleanedPhone && !/^[0-9+\s\-()]{4,20}$/.test(cleanedPhone)) {
      showValidationError('ERR_STAFF_PHONE_INVALID');
      return;
    }

    const cleanedEmail = newEmail.trim();
    if (cleanedEmail && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(cleanedEmail)) {
      showValidationError('ERR_STAFF_EMAIL_INVALID');
      return;
    }

    const tenantSlug = (currentUser.tenantSlug || '').toLowerCase();
    const prefixedUsername = tenantSlug ? `${cleanUsername}@${tenantSlug}` : cleanUsername;

    if (
      existingUsers.some((u) => {
        const uLower = u.username.toLowerCase();
        return uLower === cleanUsername || uLower === prefixedUsername;
      })
    ) {
      showValidationError('ERR_USERNAME_ALREADY_EXISTS');
      return;
    }

    const targetBranch =
      currentUser.role === 'BranchManager' ? currentUser.branchId : newBranchId;
    const branchObj = warehouses.find((w) => w.id === targetBranch);
    const resolvedBranchName = branchObj
      ? (lang === 'ar' ? branchObj.nameAr : (branchObj.nameEn || branchObj.nameAr))
      : targetBranch === 'ALL'
      ? t('allBranchesOption')
      : targetBranch;

    const token = getStoredJwtToken();
    if (!token) {
      const created = createUserAccount({
        fullName: cleanFullName,
        username: prefixedUsername,
        password: cleanPassword,
        email: cleanedEmail,
        phone: cleanedPhone,
        role: newRole,
        avatarUrl: getRoleDefaultAvatar(newRole),
        branchId: targetBranch,
        branchName: resolvedBranchName,
        isActive: true,
        notes: newNotes.trim(),
        tenantSlug: currentUser.tenantSlug
      });

      resetForm();
      await onUserCreated(created);
      onClose();
      return;
    }

    setIsSubmitting(true);
    try {
      const response = await fetch('/api/v1/users', {
        method: 'POST',
        headers: getTenantAuthHeaders(),
        body: JSON.stringify({
          fullName: cleanFullName,
          username: cleanUsername,
          password: cleanPassword,
          email: cleanedEmail,
          phone: cleanedPhone,
          role: newRole,
          branchId: targetBranch,
          notes: newNotes.trim() || null,
          avatarUrl: getRoleDefaultAvatar(newRole)
        })
      });

      const payload = await response.json().catch(() => null);
      if (!response.ok) {
        const errCode = payload?.errorCode || 'ERR_STAFF_CREATE_FAILED';
        showValidationError(errCode);
        return;
      }

      const createdUser: UserAccount = {
        ...payload,
        branchName: payload?.branchName || resolvedBranchName
      };

      resetForm();
      await onUserCreated(createdUser);
      onClose();
    } catch {
      showValidationError('ERR_NETWORK');
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <DialogPortal>
      <DialogOverlay onClick={handleClose} />
      <DialogContent
        className="w-full max-w-lg bg-card border border-border shadow-2xl rounded-2xl p-6 text-foreground"
        style={{ maxWidth: '520px' }}
      >
        {/* Modern Header */}
        <div className="flex items-center gap-3.5 mb-5">
          <div className="w-10 h-10 rounded-xl bg-primary/10 text-primary flex items-center justify-center shrink-0">
            <UserPlus className="w-5 h-5" />
          </div>
          <div>
            <h3 className="text-base font-semibold text-foreground m-0 leading-tight">
              {t('createModalTitle')}
            </h3>
            <p className="text-xs text-muted-foreground m-0 mt-1 leading-normal">
              {t('createModalSubtitle')}
            </p>
          </div>
        </div>

        {/* Error Notification */}
        {formError && (
          <div role="alert" className="flex items-center gap-2 p-3 mb-4 text-xs rounded-lg bg-destructive/10 border border-destructive/20 text-destructive">
            <AlertTriangle className="w-4 h-4 shrink-0" />
            <span>{formError}</span>
          </div>
        )}

        {/* Form Body with anti-autofill dummy inputs */}
        <form onSubmit={handleCreateUser} noValidate className="space-y-4" autoComplete="off" data-form-type="other">
          {/* Invisible decoy inputs to absorb browser password manager heuristics */}
          <input type="text" style={{ display: 'none' }} tabIndex={-1} autoComplete="username" />
          <input type="password" style={{ display: 'none' }} tabIndex={-1} autoComplete="current-password" />

          {/* Full Name */}
          <div className="space-y-1.5">
            <span className="text-xs font-semibold text-foreground/80 block">
              {t('fullNameLabel')}
            </span>
            <Input
              autoComplete="new-password"
              value={newFullName}
              onChange={(e) => setNewFullName(e.target.value)}
              placeholder={t('fullNamePlaceholder')}
              className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
            />
          </div>

          {/* Grid: Username & Password */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
            <div className="space-y-1.5">
              <Label htmlFor="staff-alias-field">
                {t('usernameLabel')}
              </Label>
              <Input
                id="staff-alias-field"
                name="zilox_staff_uname"
                autoComplete="off"
                autoCorrect="off"
                autoCapitalize="none"
                spellCheck={false}
                data-lpignore="true"
                data-1p-ignore="true"
                data-form-type="other"
                readOnly={isUsernameReadOnly}
                onFocus={() => setIsUsernameReadOnly(false)}
                onClick={() => setIsUsernameReadOnly(false)}
                value={newUsername}
                onChange={(e) =>
                  setNewUsername(e.target.value.toLowerCase().replace(/[^a-z0-9_.]/g, ''))
                }
                placeholder={t('usernamePlaceholder')}
                className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs font-mono text-xs"
              />
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="staff-security-field">
                {t('passwordLabel')}
              </Label>
              <div className="relative flex items-center">
                <Input
                  id="staff-security-field"
                  name="staff_security_field"
                  type={showPassword ? 'text' : 'password'}
                  autoComplete="new-password"
                  data-no-digit-normalize="true"
                  data-lpignore="true"
                  data-1p-ignore="true"
                  data-form-type="other"
                  value={newPassword}
                  onChange={(e) => setNewPassword(e.target.value)}
                  placeholder={t('passwordPlaceholder')}
                  className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs pl-10"
                />
                <button
                  type="button"
                  tabIndex={-1}
                  onClick={() => setShowPassword(prev => !prev)}
                  className="absolute left-3 top-1/2 -translate-y-1/2 text-muted-foreground hover:text-foreground focus:outline-none"
                  aria-label={showPassword ? 'Hide password' : 'Show password'}
                >
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
            </div>
          </div>

          {/* Grid: Role & Branch */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
            <div className="space-y-1.5">
              <Label htmlFor="role">
                {t('roleLabel')}
              </Label>
              <Select
                value={newRole}
                onValueChange={(val) => setNewRole(val as UserRole)}
              >
                <SelectTrigger
                  id="role"
                  className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
                >
                  <SelectValue placeholder={t('rolePlaceholder')} />
                </SelectTrigger>
                <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                  <SelectItem value="Cashier">
                    {t('roleCashier')}
                  </SelectItem>
                  <SelectItem value="Storekeeper">
                    {t('roleStorekeeper')}
                  </SelectItem>
                  {currentUser.role === 'SuperAdmin' && (
                    <>
                      <SelectItem value="Accountant">
                        {t('roleAccountant')}
                      </SelectItem>
                      <SelectItem value="BranchManager">
                        {t('roleBranchManager')}
                      </SelectItem>
                    </>
                  )}
                </SelectContent>
              </Select>
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="branch">
                {t('branchLabel')}
              </Label>
              <Select
                value={
                  currentUser.role === 'BranchManager'
                    ? currentUser.branchId
                    : newBranchId
                }
                onValueChange={setNewBranchId}
                disabled={currentUser.role === 'BranchManager'}
              >
                <SelectTrigger
                  id="branch"
                  className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
                >
                  <SelectValue placeholder={t('branchPlaceholder')} />
                </SelectTrigger>
                <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                  {currentUser.role === 'SuperAdmin' ? (
                    <>
                      {warehouses.map((wh) => (
                        <SelectItem key={wh.id} value={wh.id}>
                          {lang === 'ar' ? wh.nameAr : (wh.nameEn || wh.nameAr)}
                        </SelectItem>
                      ))}
                      <SelectItem value="ALL">
                        {t('allBranchesOption')}
                      </SelectItem>
                    </>
                  ) : (
                    <SelectItem value={currentUser.branchId}>
                      {currentUser.branchName}
                    </SelectItem>
                  )}
                </SelectContent>
              </Select>
            </div>
          </div>

          {/* Grid: Optional Phone & Optional Email */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3.5">
            <div className="space-y-1.5">
              <span className="text-xs font-semibold text-foreground/80 block">
                {t('phoneLabel')}
              </span>
              <Input
                type="text"
                dir="ltr"
                autoComplete="new-password"
                value={newPhone}
                onChange={(e) => setNewPhone(e.target.value)}
                placeholder={t('phonePlaceholder')}
                style={{ direction: 'ltr', textAlign: 'left' }}
                className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs font-mono text-xs text-left placeholder:text-left"
              />
            </div>

            <div className="space-y-1.5">
              <span className="text-xs font-semibold text-foreground/80 block">
                {t('emailLabel')}
              </span>
              <Input
                type="text"
                dir="ltr"
                autoComplete="new-password"
                value={newEmail}
                onChange={(e) => setNewEmail(e.target.value)}
                placeholder={t('emailPlaceholder')}
                style={{ direction: 'ltr', textAlign: 'left' }}
                className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs font-mono text-xs text-left placeholder:text-left"
              />
            </div>
          </div>

          {/* Modern Footer */}
          <div className="flex items-center justify-end gap-3 pt-4 border-t border-border/40 mt-5">
            <Button
              type="button"
              variant="outline"
              disabled={isSubmitting}
              onClick={handleClose}
              className="h-10 px-4 text-sm font-medium"
            >
              {t('cancelBtn')}
            </Button>
            <Button
              type="submit"
              disabled={isSubmitting}
              className="h-10 px-5 text-sm font-medium bg-primary text-primary-foreground shadow-sm hover:bg-primary/90 gap-2"
            >
              {isSubmitting && <Loader2 className="w-4 h-4 animate-spin" />}
              <span>{isSubmitting ? t('submittingBtn') : t('submitBtn')}</span>
            </Button>
          </div>
        </form>
      </DialogContent>
    </DialogPortal>
  );
}
