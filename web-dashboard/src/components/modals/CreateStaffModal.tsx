import React, { useState, useEffect } from 'react';
import { UserPlus, AlertTriangle, Eye, EyeOff, Loader2 } from '@/components/shared/icons';
import { UserProfile, UserRole, UserAccount } from '../../types/rbac';
import { Warehouse } from '../../types/warehouse';
import { createUserAccount } from '../../services/storageService';
import { getRoleDefaultAvatar } from '../../services/avatarService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../../lib/api-client';
import { getTranslation } from '../../lib/i18n';
import { toLatinDigits } from '../../lib/formatters';
import { useBranch } from '../../context/BranchContext';
import {
  isValidPracticalUsername,
  normalizePracticalPassword,
  normalizePracticalUsername,
  PRACTICAL_MIN_PASSWORD_LENGTH,
  resolveAuthErrorMessage
} from '../../lib/authValidation';
import { DialogPortal, DialogOverlay, DialogContent } from '../ui/dialog';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Label } from '../ui/label';
import {
  Select,
  SelectTrigger,
  SelectValue,
  SelectContent,
  SelectItem,
  SelectGroup,
  SelectLabel
} from '../ui/select';
import type { BranchSummaryOption } from '../../types/rbac';

export function resolveStaffErrorMessage(errorCodeOrMsg: unknown, lang: 'ar' | 'en'): string {
  return resolveAuthErrorMessage(errorCodeOrMsg, lang, 'ERR_STAFF_CREATE_FAILED');
}

export interface StaffLocationOption {
  id: string;
  label: string;
  kind: 'all' | 'branch' | 'real_warehouse';
}

export function buildStaffLocationOptions(
  branches: BranchSummaryOption[],
  warehouses: Warehouse[],
  currentUser: UserProfile,
  lang: 'ar' | 'en'
) {
  const realWhPrefix = getTranslation(lang, 'staffManagement.realWarehousePrefix', lang === 'ar' ? 'مخزن حقيقي' : 'Warehouse');
  const activeBranches = (branches || []).filter((b) => (b as { isActive?: boolean }).isActive !== false);
  const activeRealWarehouses = (warehouses || []).filter(
    (w) =>
      (w as { isActive?: boolean }).isActive !== false &&
      w.status !== 'maintenance' &&
      !(w.isStoreInternal || w.locationType === 'StoreInternal')
  );

  const isCallerSuperAdmin =
    currentUser.role === 'SuperAdmin' || currentUser.role === 'PlatformSuperAdmin';

  const branchOptions: StaffLocationOption[] = isCallerSuperAdmin
    ? activeBranches.map((b) => ({
        id: b.id,
        label: b.code ? `${b.code} — ${b.name}` : b.name,
        kind: 'branch'
      }))
    : activeBranches
        .filter((b) => b.id === currentUser.branchId || b.code === currentUser.branchId)
        .map((b) => ({
          id: b.id,
          label: b.code ? `${b.code} — ${b.name}` : b.name,
          kind: 'branch'
        }));

  if (!isCallerSuperAdmin && branchOptions.length === 0 && currentUser.branchId && currentUser.branchName) {
    branchOptions.push({
      id: currentUser.branchId,
      label: currentUser.branchName,
      kind: 'branch'
    });
  }

  const allowedBranchIds = new Set(branchOptions.map((b) => b.id));
  const realWarehouseOptions: StaffLocationOption[] = activeRealWarehouses
    .filter((w) => isCallerSuperAdmin || !w.branchId || allowedBranchIds.has(w.branchId))
    .map((w) => {
      const name = lang === 'ar' ? w.nameAr : (w.nameEn || w.nameAr);
      const codePrefix = w.code ? `${w.code} — ` : '';
      return {
        id: w.id,
        label: `${realWhPrefix}: ${codePrefix}${name}`,
        kind: 'real_warehouse'
      };
    });

  const defaultLocationId = isCallerSuperAdmin
    ? branchOptions[0]?.id || realWarehouseOptions[0]?.id || 'ALL'
    : currentUser.branchId || branchOptions[0]?.id || realWarehouseOptions[0]?.id || '';

  return {
    isCallerSuperAdmin,
    branchOptions,
    realWarehouseOptions,
    defaultLocationId
  };
}

export function resolveStaffScopePayload(
  targetLocationId: string,
  branchOptions: StaffLocationOption[],
  realWarehouseOptions: StaffLocationOption[],
  lang: 'ar' | 'en'
) {
  const allLabel = getTranslation(lang, 'staffManagement.allBranchesOption');
  if (targetLocationId === 'ALL') {
    return {
      branchId: 'ALL',
      allBranches: true,
      assignedBranchIds: [] as string[],
      assignedWarehouseIds: [] as string[],
      resolvedBranchName: allLabel
    };
  }

  const matchedWh = realWarehouseOptions.find((w) => w.id === targetLocationId);
  if (matchedWh) {
    return {
      branchId: matchedWh.id,
      allBranches: false,
      assignedBranchIds: [] as string[],
      assignedWarehouseIds: [matchedWh.id],
      resolvedBranchName: matchedWh.label
    };
  }

  const matchedBranch = branchOptions.find((b) => b.id === targetLocationId);
  return {
    branchId: targetLocationId,
    allBranches: false,
    assignedBranchIds: targetLocationId ? [targetLocationId] : ([] as string[]),
    assignedWarehouseIds: [] as string[],
    resolvedBranchName: matchedBranch?.label || targetLocationId
  };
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
  const { branches } = useBranch();
  const {
    isCallerSuperAdmin,
    branchOptions,
    realWarehouseOptions,
    defaultLocationId
  } = React.useMemo(
    () => buildStaffLocationOptions(branches, warehouses, currentUser, lang),
    [branches, warehouses, currentUser, lang]
  );

  const [newFullName, setNewFullName] = useState('');
  const [newUsername, setNewUsername] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [newRole, setNewRole] = useState<UserRole>('Cashier');
  const [newBranchId, setNewBranchId] = useState<string>(() => defaultLocationId);
  const [newPhone, setNewPhone] = useState('');
  const [newEmail, setNewEmail] = useState('');
  const [newNotes, setNewNotes] = useState('');
  const [formError, setFormError] = useState('');
  const [fieldErrors, setFieldErrors] = useState<{
    fullName?: string;
    username?: string;
    password?: string;
    phone?: string;
    email?: string;
  }>({});
  const [isSubmitting, setIsSubmitting] = useState(false);
  // Prevent browser password manager (Keychain / Chrome) from aggressively hijacking username input on mount
  const [isUsernameReadOnly, setIsUsernameReadOnly] = useState(true);

  useEffect(() => {
    setNewBranchId((prev) => {
      if (prev === 'ALL' && isCallerSuperAdmin) return prev;
      if (branchOptions.some((b) => b.id === prev) || realWarehouseOptions.some((w) => w.id === prev)) {
        return prev;
      }
      return defaultLocationId;
    });
  }, [branchOptions, realWarehouseOptions, defaultLocationId, isCallerSuperAdmin]);

  if (!isOpen) return null;

  const resetForm = () => {
    setNewFullName('');
    setNewUsername('');
    setNewPassword('');
    setShowPassword(false);
    setNewRole('Cashier');
    setNewBranchId(defaultLocationId);
    setNewPhone('');
    setNewEmail('');
    setNewNotes('');
    setFormError('');
    setFieldErrors({});
    setIsUsernameReadOnly(true);
  };

  const handleClose = () => {
    if (isSubmitting) return;
    resetForm();
    onClose();
  };

  const showValidationError = (
    errorOrPayload: unknown,
    targetField?: 'fullName' | 'username' | 'password' | 'phone' | 'email'
  ) => {
    const msg = resolveStaffErrorMessage(errorOrPayload, lang);
    setFormError(msg);
    if (targetField) {
      setFieldErrors(prev => ({ ...prev, [targetField]: msg }));
    } else if (errorOrPayload && typeof errorOrPayload === 'object') {
      const code = String((errorOrPayload as { errorCode?: string }).errorCode || '');
      if (code.includes('USERNAME')) setFieldErrors(prev => ({ ...prev, username: msg }));
      else if (code.includes('PASSWORD')) setFieldErrors(prev => ({ ...prev, password: msg }));
      else if (code.includes('PHONE')) setFieldErrors(prev => ({ ...prev, phone: msg }));
      else if (code.includes('EMAIL')) setFieldErrors(prev => ({ ...prev, email: msg }));
      else if (code.includes('NAME')) setFieldErrors(prev => ({ ...prev, fullName: msg }));
    }
    onError?.(msg);
  };

  const handleCreateUser = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;
    setFormError('');
    setFieldErrors({});

    if (newRole === 'SuperAdmin' || newRole === 'PlatformSuperAdmin') {
      showValidationError('ERR_FORBIDDEN_ROLE_ASSIGNMENT');
      return;
    }

    const cleanFullName = newFullName.trim();
    const cleanUsername = normalizePracticalUsername(newUsername).toLowerCase();
    const cleanPassword = normalizePracticalPassword(newPassword);

    if (!cleanFullName) {
      showValidationError('ERR_STAFF_NAME_REQUIRED', 'fullName');
      return;
    }

    if (!cleanUsername) {
      showValidationError('ERR_USERNAME_REQUIRED', 'username');
      return;
    }

    if (!isValidPracticalUsername(cleanUsername)) {
      showValidationError('ERR_INVALID_USERNAME', 'username');
      return;
    }

    if (!cleanPassword) {
      showValidationError('ERR_STAFF_PASSWORD_REQUIRED', 'password');
      return;
    }

    if (cleanPassword.length < PRACTICAL_MIN_PASSWORD_LENGTH) {
      showValidationError(
        { errorCode: 'ERR_PASSWORD_TOO_SHORT', details: { minLength: PRACTICAL_MIN_PASSWORD_LENGTH } },
        'password'
      );
      return;
    }

    const cleanedPhone = toLatinDigits(newPhone).trim();
    if (cleanedPhone && !/^[0-9+\-\s()]{4,25}$/.test(cleanedPhone)) {
      showValidationError('ERR_STAFF_PHONE_INVALID', 'phone');
      return;
    }

    const cleanedEmail = toLatinDigits(newEmail).trim().toLowerCase();
    if (cleanedEmail && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(cleanedEmail)) {
      showValidationError('ERR_STAFF_EMAIL_INVALID', 'email');
      return;
    }

    const tenantSlug = (currentUser.tenantSlug || '').toLowerCase();
    const prefixedUsername =
      tenantSlug && !cleanUsername.includes('@') ? `${cleanUsername}@${tenantSlug}` : cleanUsername;

    if (
      existingUsers.some((u) => {
        const uLower = (u.username || '').toLowerCase();
        return uLower === cleanUsername || uLower === prefixedUsername;
      })
    ) {
      showValidationError('ERR_USERNAME_ALREADY_EXISTS', 'username');
      return;
    }

    const targetLocationId =
      !isCallerSuperAdmin && newBranchId === 'ALL'
        ? currentUser.branchId
        : (newBranchId || defaultLocationId);
    const scopePayload = resolveStaffScopePayload(
      targetLocationId,
      branchOptions,
      realWarehouseOptions,
      lang
    );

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
        branchId: scopePayload.branchId,
        branchName: scopePayload.resolvedBranchName,
        allBranches: scopePayload.allBranches,
        assignedBranchIds: scopePayload.assignedBranchIds,
        assignedWarehouseIds: scopePayload.assignedWarehouseIds,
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
          branchId: scopePayload.branchId,
          allBranches: scopePayload.allBranches,
          assignedBranchIds: scopePayload.assignedBranchIds,
          assignedWarehouseIds: scopePayload.assignedWarehouseIds,
          notes: newNotes.trim() || null,
          avatarUrl: getRoleDefaultAvatar(newRole)
        })
      });

      const payload = await response.json().catch(() => null);
      if (!response.ok) {
        showValidationError(payload || 'ERR_STAFF_CREATE_FAILED');
        return;
      }

      const createdUser: UserAccount = {
        ...payload,
        branchName: payload?.branchName || scopePayload.resolvedBranchName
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
              onChange={(e) => {
                setNewFullName(e.target.value);
                if (fieldErrors.fullName) setFieldErrors(prev => ({ ...prev, fullName: undefined }));
              }}
              placeholder={t('fullNamePlaceholder')}
              className={`h-10 border bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs ${fieldErrors.fullName ? 'border-destructive' : 'border-border/80'}`}
            />
            {fieldErrors.fullName && (
              <p className="text-[11px] font-medium text-destructive m-0">{fieldErrors.fullName}</p>
            )}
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
                onChange={(e) => {
                  setNewUsername(toLatinDigits(e.target.value));
                  if (fieldErrors.username) setFieldErrors(prev => ({ ...prev, username: undefined }));
                }}
                placeholder={t('usernamePlaceholder')}
                className={`h-10 border bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs text-xs ${fieldErrors.username ? 'border-destructive' : 'border-border/80'}`}
              />
              {fieldErrors.username ? (
                <p className="text-[11px] font-medium text-destructive m-0">{fieldErrors.username}</p>
              ) : (
                <p className="text-[11px] text-muted-foreground m-0">{getTranslation(lang, 'auth.hints.username')}</p>
              )}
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
                  data-lpignore="true"
                  data-1p-ignore="true"
                  data-form-type="other"
                  value={newPassword}
                  onChange={(e) => {
                    setNewPassword(toLatinDigits(e.target.value));
                    if (fieldErrors.password) setFieldErrors(prev => ({ ...prev, password: undefined }));
                  }}
                  placeholder={t('passwordPlaceholder')}
                  className={`h-10 border bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs pl-10 ${fieldErrors.password ? 'border-destructive' : 'border-border/80'}`}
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
              {fieldErrors.password ? (
                <p className="text-[11px] font-medium text-destructive m-0">{fieldErrors.password}</p>
              ) : (
                <p className="text-[11px] text-muted-foreground m-0">{getTranslation(lang, 'auth.hints.passwordMin6')}</p>
              )}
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
                  <SelectItem value="Driver">
                    {t('roleDriver')}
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
                value={newBranchId || defaultLocationId}
                onValueChange={setNewBranchId}
                disabled={!isCallerSuperAdmin && branchOptions.length <= 1 && realWarehouseOptions.length === 0}
              >
                <SelectTrigger
                  id="branch"
                  className="h-10 border border-border/80 bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs"
                >
                  <SelectValue placeholder={t('branchPlaceholder')} />
                </SelectTrigger>
                <SelectContent className="bg-popover text-popover-foreground border-border shadow-xl">
                  {isCallerSuperAdmin && (
                    <SelectGroup>
                      <SelectLabel>{t('scopeGeneralGroup')}</SelectLabel>
                      <SelectItem value="ALL">
                        {t('allBranchesOption')}
                      </SelectItem>
                    </SelectGroup>
                  )}
                  {branchOptions.length > 0 && (
                    <SelectGroup>
                      <SelectLabel>{t('scopeBranchesGroup')}</SelectLabel>
                      {branchOptions.map((opt) => (
                        <SelectItem key={opt.id} value={opt.id}>
                          {opt.label}
                        </SelectItem>
                      ))}
                    </SelectGroup>
                  )}
                  {realWarehouseOptions.length > 0 && (
                    <SelectGroup>
                      <SelectLabel>{t('scopeRealWarehousesGroup')}</SelectLabel>
                      {realWarehouseOptions.map((opt) => (
                        <SelectItem key={opt.id} value={opt.id}>
                          {opt.label}
                        </SelectItem>
                      ))}
                    </SelectGroup>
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
                type="tel"
                dir={newPhone ? 'ltr' : (lang === 'ar' ? 'rtl' : 'ltr')}
                autoComplete="new-password"
                value={newPhone}
                onChange={(e) => {
                  setNewPhone(toLatinDigits(e.target.value));
                  if (fieldErrors.phone) setFieldErrors(prev => ({ ...prev, phone: undefined }));
                }}
                placeholder={t('phonePlaceholder')}
                className={`h-10 border bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs text-xs text-start font-sans ${fieldErrors.phone ? 'border-destructive' : 'border-border/80'}`}
              />
              {fieldErrors.phone && (
                <p className="text-[11px] font-medium text-destructive m-0">{fieldErrors.phone}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <span className="text-xs font-semibold text-foreground/80 block">
                {t('emailLabel')}
              </span>
              <Input
                type="email"
                dir="ltr"
                autoComplete="new-password"
                value={newEmail}
                onChange={(e) => {
                  setNewEmail(toLatinDigits(e.target.value));
                  if (fieldErrors.email) setFieldErrors(prev => ({ ...prev, email: undefined }));
                }}
                placeholder={t('emailPlaceholder')}
                className={`h-10 border bg-background focus:border-primary focus:ring-1 focus:ring-primary shadow-xs text-xs text-left font-sans ${fieldErrors.email ? 'border-destructive' : 'border-border/80'}`}
              />
              {fieldErrors.email && (
                <p className="text-[11px] font-medium text-destructive m-0">{fieldErrors.email}</p>
              )}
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
