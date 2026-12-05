import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { createPortal } from 'react-dom';
import {
  Search,
  RefreshCw,
  Filter,
  Clock,
  ArrowRight,
  ArrowLeft,
  Lock,
  Sparkles,
  Loader2,
  X,
  ChevronLeft,
  ChevronRight,
  AlertCircle,
  Copy,
  Check,
  Eye,
  Calendar
} from '@/components/shared/icons';
import { getTranslation, MESSAGES } from '../../lib/i18n';
import { formatLatinNumber, toLatinDigits } from '../../lib/formatters';
import { getTenantAuthHeaders } from '../../lib/api-client';
import { getAuthToken } from '../../services/purchasesService';
import { getStoredAuditLogs } from '../../services/storageService';
import { useTenantPlan } from '../../hooks/useTenantPlan';
import { Button } from '../ui/button';
import { Input } from '../ui/input';

interface AuditLogEntry {
  id: string;
  tenantId?: string | null;
  userId: string;
  userName: string;
  actionType: string;
  entityName: string;
  entityId: string;
  oldValuesJson?: string | null;
  newValuesJson?: string | null;
  ipAddress?: string | null;
  createdAt: string;
  entityDisplayCode?: string | null;
  employeeFullName?: string | null;
  employeeEmail?: string | null;
  employeeRole?: string | null;
}

interface AuditLogPageResponse {
  items: AuditLogEntry[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  availableUsers: string[];
  availableActionTypes: string[];
}

interface AuditLogViewProps {
  lang: 'ar' | 'en';
}

type ModuleFilter = 'ALL' | 'sales' | 'purchases' | 'treasury' | 'inventory' | 'staff' | 'system';
type DatePreset = 'all' | 'today' | 'last7' | 'last30' | 'custom';

interface DiffFieldRow {
  key: string;
  label: string;
  hasOld: boolean;
  hasNew: boolean;
  oldFormatted: string | null;
  newFormatted: string | null;
  isTechnicalId: boolean;
}

const UUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const MODULE_ENTITY_MAP: Record<Exclude<ModuleFilter, 'ALL'>, string[]> = {
  sales: [
    'sales_invoices',
    'salesinvoice',
    'sales_invoice_items',
    'sales_quotations',
    'sales_returns',
    'rma_return_requests',
    'installment_contracts',
    'customers',
    'customer',
    'loyalty_settings',
    'loyalty_rewards',
    'loyalty_redemption_vouchers',
    'loyalty_notifications',
    'pos_shifts',
    'cashier_shifts',
    'price_lists',
    'delivery_shipments',
    'driver_cod_settlements'
  ],
  purchases: ['purchase_bills', 'purchase_returns', 'suppliers', 'goods_receipt_orders'],
  treasury: ['cash_boxes', 'treasury_transactions', 'expense_vouchers', 'expense_categories', 'recurring_expenses', 'partners'],
  inventory: [
    'warehouse_stock',
    'stock_movements',
    'stock_transfers',
    'stock_counts',
    'products',
    'categories',
    'product_bundles',
    'opening_balance_batches',
    'warehousefloorlayout',
    'warehousefloorbinallocation',
    'product_serials',
    'warehouses',
    'product_quantity_tiers',
    'product_bundle_items',
    'defective_items',
    'warehouse_dispatch_orders'
  ],
  staff: ['users', 'staff_users', 'employees', 'employee_financial_transactions'],
  system: ['tenants', 'tenant', 'tenant_support_tokens', 'branches', 'settings', 'audit_logs', 'privacy_settings', 'shift_configurations']
};

function flattenAuditPayload(
  obj: Record<string, unknown> | null,
  prefix = '',
  depth = 0
): Record<string, unknown> | null {
  if (!obj) return null;
  const result: Record<string, unknown> = {};
  for (const [key, value] of Object.entries(obj)) {
    const flatKey = prefix ? `${prefix}.${key}` : key;
    if (
      depth < 2 &&
      value !== null &&
      typeof value === 'object' &&
      !Array.isArray(value)
    ) {
      const nested = flattenAuditPayload(value as Record<string, unknown>, flatKey, depth + 1);
      if (nested && Object.keys(nested).length > 0) {
        Object.assign(result, nested);
        continue;
      }
    }
    result[flatKey] = value;
  }
  return result;
}

function safeParseJsonObject(raw?: string | null): Record<string, unknown> | null {
  if (!raw || !raw.trim()) return null;
  try {
    const parsed = JSON.parse(raw);
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      return parsed as Record<string, unknown>;
    }
    return { value: parsed };
  } catch {
    return null;
  }
}

function getBaghdadDateString(daysOffset = 0): string {
  const now = new Date(Date.now() + daysOffset * 24 * 60 * 60 * 1000);
  try {
    const parts = new Intl.DateTimeFormat('en-CA', {
      timeZone: 'Asia/Baghdad',
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      numberingSystem: 'latn'
    }).formatToParts(now);
    const get = (t: string) => parts.find(p => p.type === t)?.value || '';
    const y = get('year');
    const m = get('month');
    const d = get('day');
    if (y && m && d) return `${y}-${m}-${d}`;
  } catch {
    // Fallback to UTC ISO date
  }
  return now.toISOString().slice(0, 10);
}

function formatExplicitTimestamp(iso: string): string {
  const date = new Date(toLatinDigits(iso));
  if (Number.isNaN(date.getTime())) return '—';
  try {
    const parts = new Intl.DateTimeFormat('en-US', {
      timeZone: 'Asia/Baghdad',
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      hour12: true,
      numberingSystem: 'latn'
    }).formatToParts(date);
    const get = (t: string) => parts.find(p => p.type === t)?.value || '';
    const dayPeriod = (get('dayPeriod') || '').toUpperCase();
    return `${get('year')}/${get('month')}/${get('day')} • ${get('hour')}:${get('minute')} ${dayPeriod}`.trim();
  } catch {
    const pad = (n: number) => String(n).padStart(2, '0');
    const hrs = date.getHours();
    const ampm = hrs >= 12 ? 'PM' : 'AM';
    const hr12 = hrs % 12 || 12;
    return `${date.getFullYear()}/${pad(date.getMonth() + 1)}/${pad(date.getDate())} • ${pad(hr12)}:${pad(date.getMinutes())} ${ampm}`;
  }
}

function formatRelativeTimeLabel(iso: string, lang: 'ar' | 'en'): string {
  const date = new Date(toLatinDigits(iso));
  if (Number.isNaN(date.getTime())) return '';
  const diffSec = Math.max(0, Math.floor((Date.now() - date.getTime()) / 1000));
  if (diffSec < 60) {
    return getTranslation(lang, 'auditLog.relativeTime.justNow');
  }
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) {
    return getTranslation(lang, 'auditLog.relativeTime.minutesAgo').replace('{count}', String(diffMin));
  }
  const diffHr = Math.floor(diffMin / 60);
  if (diffHr < 24) {
    return getTranslation(lang, 'auditLog.relativeTime.hoursAgo').replace('{count}', String(diffHr));
  }
  const diffDays = Math.floor(diffHr / 24);
  if (diffDays === 1) {
    return getTranslation(lang, 'auditLog.relativeTime.yesterday');
  }
  return getTranslation(lang, 'auditLog.relativeTime.daysAgo').replace('{count}', String(diffDays));
}

function humanizeCodeFallback(code: string): string {
  return toLatinDigits(code)
    .replace(/\./g, ' • ')
    .replace(/[_-]+/g, ' ')
    .replace(/([a-z])([A-Z])/g, '$1 $2')
    .trim();
}

function getInitials(name: string): string {
  const clean = (name || '').trim();
  if (!clean) return 'U';
  const parts = clean.split(/\s+/).filter(Boolean);
  if (parts.length >= 2) {
    return `${parts[0][0]}${parts[1][0]}`.toUpperCase();
  }
  return clean.slice(0, 2).toUpperCase();
}

function resolveDictLookup(lang: 'ar' | 'en', section: 'actions' | 'entities' | 'fields' | 'enumValues', rawKey: string): string | null {
  const auditDict = MESSAGES[lang]?.auditLog?.[section] as Record<string, string> | undefined;
  if (!auditDict || !rawKey) return null;
  if (rawKey in auditDict) return auditDict[rawKey];
  const lower = rawKey.toLowerCase();
  const matchedKey = Object.keys(auditDict).find(k => k.toLowerCase() === lower);
  return matchedKey ? auditDict[matchedKey] : null;
}

export default function AuditLogView({ lang }: AuditLogViewProps) {
  const isAr = lang === 'ar';
  const t = useCallback((key: string, fallback?: string) => getTranslation(lang, `auditLog.${key}`, fallback), [lang]);
  const { canAccess, openUpgradeModal } = useTenantPlan();
  const isAuditAllowed = canAccess('AuditLog');

  const [entries, setEntries] = useState<AuditLogEntry[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [availableUsers, setAvailableUsers] = useState<string[]>([]);
  const [availableActionTypes, setAvailableActionTypes] = useState<string[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [errorMsg, setErrorMsg] = useState('');
  const [isLocalMode, setIsLocalMode] = useState(false);

  // Filters
  const [userFilter, setUserFilter] = useState('');
  const [moduleFilter, setModuleFilter] = useState<ModuleFilter>('ALL');
  const [actionFilter, setActionFilter] = useState('ALL');
  const [datePreset, setDatePreset] = useState<DatePreset>('all');
  const [dateFrom, setDateFrom] = useState('');
  const [dateTo, setDateTo] = useState('');
  const [searchTerm, setSearchTerm] = useState('');

  // Slide-over inspection drawer & copy state
  const [inspectedEntry, setInspectedEntry] = useState<AuditLogEntry | null>(null);
  const [showTechnicalMeta, setShowTechnicalMeta] = useState(false);
  const [copiedId, setCopiedId] = useState<string | null>(null);

  const pageSize = 20;

  const handleDatePresetChange = (preset: DatePreset) => {
    setDatePreset(preset);
    setPage(1);
    if (preset === 'all') {
      setDateFrom('');
      setDateTo('');
    } else if (preset === 'today') {
      const today = getBaghdadDateString(0);
      setDateFrom(today);
      setDateTo(today);
    } else if (preset === 'last7') {
      setDateFrom(getBaghdadDateString(-6));
      setDateTo(getBaghdadDateString(0));
    } else if (preset === 'last30') {
      setDateFrom(getBaghdadDateString(-29));
      setDateTo(getBaghdadDateString(0));
    }
  };

  const applyLocalAuditFallback = useCallback(() => {
    const allLogs = getStoredAuditLogs();
    const usersSet = new Set<string>();
    const actionsSet = new Set<string>();
    allLogs.forEach((l) => {
      if (l.userName || l.userId) usersSet.add(l.userName || l.userId);
      if (l.actionType) actionsSet.add(l.actionType);
    });

    const normSearch = toLatinDigits(searchTerm).trim().toLowerCase();
    const normUser = userFilter.trim().toLowerCase();
    const fromTime = dateFrom ? new Date(`${dateFrom}T00:00:00Z`).getTime() : null;
    const toExclusiveTime = dateTo
      ? new Date(`${dateTo}T00:00:00Z`).getTime() + 24 * 60 * 60 * 1000
      : null;

    const moduleAllowedEntities =
      moduleFilter !== 'ALL' ? MODULE_ENTITY_MAP[moduleFilter] : null;

    const filtered = allLogs.filter((al) => {
      if (normUser && !`${al.userName} ${al.userId}`.toLowerCase().includes(normUser)) {
        return false;
      }
      if (moduleAllowedEntities && !moduleAllowedEntities.includes(al.entityName.toLowerCase())) {
        return false;
      }
      if (actionFilter && actionFilter !== 'ALL' && al.actionType.toUpperCase() !== actionFilter.toUpperCase()) {
        return false;
      }
      if (normSearch) {
        const hay = `${al.entityId} ${al.entityName} ${al.actionType} ${al.userName} ${al.userId} ${al.oldValuesJson || ''} ${al.newValuesJson || ''}`.toLowerCase();
        if (!hay.includes(normSearch)) return false;
      }
      const ts = new Date(al.createdAt).getTime();
      if (fromTime !== null && !Number.isNaN(ts) && ts < fromTime) return false;
      if (toExclusiveTime !== null && !Number.isNaN(ts) && ts >= toExclusiveTime) return false;
      return true;
    });

    const total = filtered.length;
    const computedTotalPages = Math.max(1, Math.ceil(total / pageSize));
    const safePage = Math.min(page, computedTotalPages);
    const paged = filtered.slice((safePage - 1) * pageSize, safePage * pageSize);

    setEntries(paged);
    setTotalCount(total);
    setTotalPages(computedTotalPages);
    setAvailableUsers(Array.from(usersSet).sort());
    setAvailableActionTypes(Array.from(actionsSet).sort());
    setIsLocalMode(true);
    setErrorMsg('');
  }, [page, userFilter, moduleFilter, actionFilter, searchTerm, dateFrom, dateTo]);

  const loadAuditLogs = useCallback(async () => {
    if (!isAuditAllowed) return;
    const token = getAuthToken();
    if (!token) {
      applyLocalAuditFallback();
      return;
    }

    setIsLoading(true);
    setErrorMsg('');
    try {
      const qs = new URLSearchParams();
      qs.set('page', String(page));
      qs.set('pageSize', String(pageSize));
      if (userFilter) qs.set('userId', userFilter);
      if (moduleFilter && moduleFilter !== 'ALL') qs.set('module', moduleFilter);
      if (actionFilter && actionFilter !== 'ALL') qs.set('actionType', actionFilter);
      if (searchTerm.trim()) qs.set('search', searchTerm.trim());
      if (dateFrom) qs.set('dateFrom', dateFrom);
      if (dateTo) qs.set('dateTo', dateTo);

      const res = await fetch(`/api/audit-logs?${qs.toString()}`, {
        headers: getTenantAuthHeaders()
      });
      const json = await res.json().catch(() => null);
      if (!res.ok) {
        if (res.status === 403 && json?.errorCode === 'ERR_PLAN_FEATURE_LOCKED') {
          openUpgradeModal('Pro', 'AuditLog');
          setErrorMsg(getTranslation(lang, 'errors.ERR_PLAN_FEATURE_LOCKED', t('loadError')));
          return;
        }
        if (res.status === 403) {
          const errCode = json?.errorCode || 'ERR_FORBIDDEN_ACTION';
          setErrorMsg(getTranslation(lang, `errors.ERR.AUDIT.${errCode}`, getTranslation(lang, `errors.${errCode}`, t('loadError'))));
          return;
        }
        setErrorMsg(t('loadError'));
        return;
      }
      const data: AuditLogPageResponse | undefined = json?.data;
      if (data) {
        setIsLocalMode(false);
        setEntries(Array.isArray(data.items) ? data.items : []);
        setTotalCount(Number(data.totalCount) || 0);
        setTotalPages(Math.max(1, Number(data.totalPages) || 1));
        setAvailableUsers(Array.isArray(data.availableUsers) ? data.availableUsers : []);
        setAvailableActionTypes(Array.isArray(data.availableActionTypes) ? data.availableActionTypes : []);
      } else {
        setErrorMsg(t('loadError'));
      }
    } catch {
      setErrorMsg(t('loadError'));
    } finally {
      setIsLoading(false);
    }
  }, [isAuditAllowed, lang, openUpgradeModal, page, userFilter, moduleFilter, actionFilter, searchTerm, dateFrom, dateTo, applyLocalAuditFallback, t]);

  useEffect(() => {
    loadAuditLogs();
  }, [loadAuditLogs]);

  useEffect(() => {
    const onLocalUpdated = () => {
      loadAuditLogs();
    };
    window.addEventListener('zilox_audit_logs_updated', onLocalUpdated);
    return () => window.removeEventListener('zilox_audit_logs_updated', onLocalUpdated);
  }, [loadAuditLogs]);

  useEffect(() => {
    if (!inspectedEntry) return;
    const prevOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setInspectedEntry(null);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.body.style.overflow = prevOverflow;
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [inspectedEntry]);

  const getActionLabel = useCallback((action: string) => {
    const mapped = resolveDictLookup(lang, 'actions', action);
    if (mapped) return mapped;
    return t('unknownActionFallback').replace('{code}', humanizeCodeFallback(action));
  }, [lang, t]);

  const getActionBadgeClass = (action: string) => {
    const upper = (action || '').toUpperCase();
    if (
      upper.includes('VOID') ||
      upper.includes('DELETE') ||
      upper.includes('CANCEL') ||
      upper.includes('RESET') ||
      upper.includes('REJECT') ||
      upper === 'TREASURY_PAYMENT'
    ) {
      return 'bg-rose-500/10 text-rose-700 dark:text-rose-300 border border-rose-500/25';
    }
    if (
      upper.startsWith('CREATE') ||
      upper === 'APPROVE' ||
      upper === 'BACKUP_EXPORT' ||
      upper === 'TREASURY_RECEIPT'
    ) {
      return 'bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 border border-emerald-500/25';
    }
    if (
      upper.includes('OVERRIDE') ||
      upper.includes('DISCOUNT') ||
      upper.includes('PRICE') ||
      upper.includes('UPDATE') ||
      upper.includes('SAVE') ||
      upper.includes('RESTORE') ||
      upper.includes('PRIVACY') ||
      upper.includes('SUPPORT') ||
      upper.includes('DISCREPANCY')
    ) {
      return 'bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25';
    }
    return 'bg-sky-500/10 text-sky-700 dark:text-sky-300 border border-sky-500/25';
  };

  const getEntityLabel = useCallback((entityName: string) => {
    const mapped = resolveDictLookup(lang, 'entities', entityName);
    if (mapped) return mapped;
    return humanizeCodeFallback(entityName);
  }, [lang]);

  const getHumanEntityReference = useCallback((entry: AuditLogEntry): { label: string; copyValue: string } => {
    if (entry.entityDisplayCode && entry.entityDisplayCode.trim()) {
      return {
        label: toLatinDigits(entry.entityDisplayCode.trim()),
        copyValue: entry.entityDisplayCode.trim()
      };
    }

    const newObj = safeParseJsonObject(entry.newValuesJson);
    const oldObj = safeParseJsonObject(entry.oldValuesJson);
    const merged = { ...(oldObj || {}), ...(newObj || {}) };

    const code = typeof merged.Code === 'string' ? merged.Code : (typeof merged.code === 'string' ? merged.code : '');
    const name = typeof merged.Name === 'string' ? merged.Name : (typeof merged.name === 'string' ? merged.name : '');
    if (code && name) {
      return { label: toLatinDigits(`${code} • ${name}`), copyValue: `${code} • ${name}` };
    }

    const candidates = [
      merged.rmaNumber,
      merged.contractNumber,
      merged.voucherCode,
      merged.BillNumber,
      merged.billNumber,
      merged.VoucherNumber,
      merged.voucherNumber,
      merged.InvoiceNumber,
      merged.invoiceNumber,
      merged.ReceiptVoucherNumber,
      merged.BatchReference,
      merged.ShiftCode,
      merged.shiftCode,
      merged.movementNumber,
      merged.referenceNumber,
      merged.partnerName,
      merged.employeeName,
      merged.fullName,
      merged.companyName,
      merged.CompanyName,
      merged.warehouseName,
      merged.rewardTitle,
      merged.Title,
      merged.title,
      merged.Sku,
      merged.sku,
      merged.productName,
      merged.ProductName,
      merged.customerName,
      merged.CustomerName,
      name,
      code
    ];
    for (const c of candidates) {
      if (typeof c === 'string' && c.trim() && !UUID_REGEX.test(c.trim())) {
        return { label: toLatinDigits(c.trim()), copyValue: c.trim() };
      }
    }

    if (entry.entityId && !UUID_REGEX.test(entry.entityId.trim())) {
      return { label: toLatinDigits(entry.entityId.trim()), copyValue: entry.entityId.trim() };
    }

    const shortRef = entry.entityId ? `#${entry.entityId.slice(0, 8).toUpperCase()}` : '—';
    return { label: shortRef, copyValue: entry.entityId || '' };
  }, []);

  const formatHumanValue = useCallback((key: string, val: unknown): string => {
    if (val === null || val === undefined || val === '') return '—';
    if (typeof val === 'boolean') {
      return resolveDictLookup(lang, 'enumValues', String(val)) || (val ? 'Yes' : 'No');
    }
    if (typeof val === 'number') {
      return formatLatinNumber(val, { maximumFractionDigits: 4 });
    }
    if (Array.isArray(val)) {
      if (val.length === 0) return '—';
      const formattedItems = val.map((item) => {
        if (item !== null && typeof item === 'object') {
          return toLatinDigits(JSON.stringify(item));
        }
        const rawItem = String(item).trim();
        return resolveDictLookup(lang, 'enumValues', rawItem) || toLatinDigits(rawItem);
      });
      return formattedItems.join(' • ');
    }
    if (typeof val === 'object') {
      return toLatinDigits(JSON.stringify(val));
    }

    const strVal = String(val).trim();
    const lowerKey = key.toLowerCase();
    const mappedEnum = resolveDictLookup(lang, 'enumValues', strVal);
    if (mappedEnum) return mappedEnum;

    if (UUID_REGEX.test(strVal)) {
      return `#${strVal.slice(0, 8).toUpperCase()}`;
    }

    if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(strVal)) {
      return formatExplicitTimestamp(strVal);
    }

    // Format numeric string values cleanly with thousand separators unless it's an account/phone/year/code field
    const isIdentifierField =
      lowerKey.includes('number') ||
      lowerKey.includes('code') ||
      lowerKey.includes('sku') ||
      lowerKey.includes('phone') ||
      lowerKey.includes('id');

    if (!isIdentifierField && /^-?\d+(\.\d+)?$/.test(strVal)) {
      return formatLatinNumber(Number(strVal), { maximumFractionDigits: 4 });
    }

    return toLatinDigits(strVal);
  }, [lang]);

  const extractDiffFields = useCallback((entry: AuditLogEntry): DiffFieldRow[] => {
    const oldObj = flattenAuditPayload(safeParseJsonObject(entry.oldValuesJson));
    const newObj = flattenAuditPayload(safeParseJsonObject(entry.newValuesJson));
    if (!oldObj && !newObj) return [];

    const rawKeys = Array.from(new Set([
      ...(oldObj ? Object.keys(oldObj) : []),
      ...(newObj ? Object.keys(newObj) : [])
    ]));

    const priorityKeys = new Set([
      'cashboxbalance',
      'supplierbalance',
      'customerbalance',
      'nettotal',
      'paidamount',
      'remainingamount',
      'totalamount',
      'paymentmethod',
      'customername',
      'amount',
      'accounttype',
      'openingbalance',
      'quantity',
      'newquantity',
      'minsellingprice',
      'sellingprice',
      'reason',
      'sourcetype',
      'productname',
      'sku',
      'isenabled',
      'isloyaltyenabled',
      'isrewardscatalogenabled',
      'shiftcode',
      'status',
      'gridcols',
      'gridrows',
      'elementcount',
      'deletedcounts.salesinvoices',
      'deletedcounts.products',
      'deletedcounts.stockmovements',
      'deletedcounts.customers',
      'deletedcounts.purchasebills',
      'deletedcounts.treasurytransactions',
      'resetcounts.cashboxesbalancezeroed',
      'resetcounts.walkincustomersreset',
      'warehousesrestored',
      'productsrestored',
      'salesrestored',
      'vouchersrestored',
      'accessmode',
      'mustchangepassword'
    ]);

    const getPriority = (k: string, hasOld: boolean, hasNew: boolean, rawOld: unknown, rawNew: unknown, isTechId: boolean) => {
      if (isTechId) return 4;
      const lower = k.toLowerCase();
      if (priorityKeys.has(lower)) return 0;
      if ((lower.startsWith('deletedcounts.') || lower.startsWith('resetcounts.')) && typeof rawNew === 'number' && rawNew > 0) {
        return 1;
      }
      const isUnchanged = hasOld && hasNew && JSON.stringify(rawOld) === JSON.stringify(rawNew);
      if (isUnchanged) return 3;
      return 2;
    };

    const rows = rawKeys
      .filter((k) => {
        const hasOld = Boolean(oldObj && k in oldObj);
        const hasNew = Boolean(newObj && k in newObj);
        const rawOld = hasOld ? oldObj![k] : null;
        const rawNew = hasNew ? newObj![k] : null;
        const bothEmptyArrays = Array.isArray(rawOld) && rawOld.length === 0 && Array.isArray(rawNew) && rawNew.length === 0;
        if (bothEmptyArrays) return false;
        const lower = k.toLowerCase();
        // Omit 0-count rows from nested reset summaries so deleted/zeroed items stand out clearly
        if ((lower.startsWith('deletedcounts.') || lower.startsWith('resetcounts.')) && !hasOld && rawNew === 0) {
          return false;
        }
        return true;
      })
      .map((k) => {
      const hasOld = Boolean(oldObj && k in oldObj);
      const hasNew = Boolean(newObj && k in newObj);
      const rawOld = hasOld ? oldObj![k] : null;
      const rawNew = hasNew ? newObj![k] : null;
      const mappedField = resolveDictLookup(lang, 'fields', k);
      const label = mappedField || humanizeCodeFallback(k);
      const isTechId =
        k.toLowerCase().endsWith('id') &&
        ((typeof rawOld === 'string' && UUID_REGEX.test(rawOld)) ||
          (typeof rawNew === 'string' && UUID_REGEX.test(rawNew)));

      return {
        row: {
          key: k,
          label,
          hasOld,
          hasNew,
          oldFormatted: hasOld ? formatHumanValue(k, rawOld) : null,
          newFormatted: hasNew ? formatHumanValue(k, rawNew) : null,
          isTechnicalId: isTechId
        } satisfies DiffFieldRow,
        priority: getPriority(k, hasOld, hasNew, rawOld, rawNew, isTechId)
      };
    });

    // Prioritize changed financial/summary business fields over unchanged or internal ID fields
    return rows.sort((a, b) => a.priority - b.priority).map(item => item.row);
  }, [formatHumanValue, lang]);

  const handleCopyRef = async (entryId: string, copyValue: string) => {
    if (!copyValue) return;
    try {
      await navigator.clipboard.writeText(copyValue);
      setCopiedId(entryId);
      setTimeout(() => {
        setCopiedId(prev => (prev === entryId ? null : prev));
      }, 1500);
    } catch {
      // Clipboard API unavailable
    }
  };

  const resetFilters = () => {
    setUserFilter('');
    setModuleFilter('ALL');
    setActionFilter('ALL');
    setDatePreset('all');
    setDateFrom('');
    setDateTo('');
    setSearchTerm('');
    setPage(1);
  };

  const hasActiveFilters = Boolean(
    userFilter || moduleFilter !== 'ALL' || actionFilter !== 'ALL' || datePreset !== 'all' || dateFrom || dateTo || searchTerm
  );

  const inspectedDiffs = useMemo(() => {
    if (!inspectedEntry) return [];
    const all = extractDiffFields(inspectedEntry);
    if (showTechnicalMeta) return all;
    const businessOnly = all.filter(d => !d.isTechnicalId);
    return businessOnly.length > 0 ? businessOnly : all;
  }, [inspectedEntry, extractDiffFields, showTechnicalMeta]);

  if (!isAuditAllowed) {
    return (
      <div className="view-content-wrapper fade-in" dir={isAr ? 'rtl' : 'ltr'}>
        <div className="bg-card border border-border rounded-2xl p-8 text-center max-w-lg mx-auto my-12 space-y-3 shadow-xs">
          <div className="w-12 h-12 rounded-xl bg-primary/10 text-primary flex items-center justify-center mx-auto">
            <Lock className="w-6 h-6" />
          </div>
          <h2 className="text-base font-bold text-foreground m-0">{t('proLockedTitle')}</h2>
          <p className="text-xs text-muted-foreground m-0">{t('pageSubtitle')}</p>
          <Button
            type="button"
            onClick={() => openUpgradeModal('Pro', 'AuditLog')}
            className="h-9 px-4 text-xs font-bold gap-1.5"
          >
            <Sparkles className="w-3.5 h-3.5" />
            <span>{getTranslation(lang, 'installmentsDue.upgradeBtn')}</span>
          </Button>
        </div>
      </div>
    );
  }

  return (
    <div className="view-content-wrapper fade-in space-y-5" dir={isAr ? 'rtl' : 'ltr'}>
      {/* Top Filter & Search Bar */}
      <div className="bg-card border border-border rounded-2xl p-4 shadow-2xs space-y-3">
        {isLocalMode && (
          <div className="flex items-center justify-end">
            <span className="inline-flex items-center px-2.5 py-1 rounded-lg bg-amber-500/10 text-amber-700 dark:text-amber-300 border border-amber-500/25 text-[11px] font-bold">
              {t('localModeBadge')}
            </span>
          </div>
        )}
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-12 gap-3 items-center">
          {/* Search Input */}
          <div className="relative lg:col-span-3">
            <Search className="w-4 h-4 text-muted-foreground absolute top-1/2 -translate-y-1/2 start-3 pointer-events-none" />
            <Input
              type="text"
              value={searchTerm}
              onChange={(e) => {
                setSearchTerm(e.target.value);
                setPage(1);
              }}
              placeholder={t('searchPlaceholder')}
              className="h-9 ps-9 text-xs bg-background border-input rounded-xl"
            />
          </div>

          {/* Employee Filter */}
          <div className="lg:col-span-2">
            <select
              value={userFilter}
              onChange={(e) => {
                setUserFilter(e.target.value);
                setPage(1);
              }}
              aria-label={t('filterUserLabel')}
              className="h-9 w-full px-3 rounded-xl border border-input bg-background text-xs font-medium text-foreground focus:outline-none focus:border-primary"
            >
              <option value="">{t('filterAllUsers')}</option>
              {availableUsers.map(u => (
                <option key={u} value={u}>{u}</option>
              ))}
            </select>
          </div>

          {/* Module / Entity Group Filter */}
          <div className="lg:col-span-2">
            <select
              value={moduleFilter}
              onChange={(e) => {
                setModuleFilter(e.target.value as ModuleFilter);
                setPage(1);
              }}
              aria-label={t('filterModuleLabel')}
              className="h-9 w-full px-3 rounded-xl border border-input bg-background text-xs font-medium text-foreground focus:outline-none focus:border-primary"
            >
              {(['ALL', 'sales', 'purchases', 'treasury', 'inventory', 'staff', 'system'] as ModuleFilter[]).map(mod => (
                <option key={mod} value={mod}>{t(`modules.${mod}`)}</option>
              ))}
            </select>
          </div>

          {/* Action Type Filter */}
          <div className="lg:col-span-2">
            <select
              value={actionFilter}
              onChange={(e) => {
                setActionFilter(e.target.value);
                setPage(1);
              }}
              aria-label={t('filterActionLabel')}
              className="h-9 w-full px-3 rounded-xl border border-input bg-background text-xs font-medium text-foreground focus:outline-none focus:border-primary"
            >
              <option value="ALL">{t('filterAllActions')}</option>
              {availableActionTypes.map(act => (
                <option key={act} value={act}>{getActionLabel(act)}</option>
              ))}
            </select>
          </div>

          {/* Date Range Preset + Reset + Refresh */}
          <div className="lg:col-span-3 flex items-center gap-2">
            <div className="relative flex-1">
              <Calendar className="w-3.5 h-3.5 text-muted-foreground absolute top-1/2 -translate-y-1/2 start-2.5 pointer-events-none" />
              <select
                value={datePreset}
                onChange={(e) => handleDatePresetChange(e.target.value as DatePreset)}
                aria-label={t('filterDatePresetLabel')}
                className="h-9 w-full ps-8 pe-2 rounded-xl border border-input bg-background text-xs font-medium text-foreground focus:outline-none focus:border-primary"
              >
                {(['all', 'today', 'last7', 'last30', 'custom'] as DatePreset[]).map(p => (
                  <option key={p} value={p}>{t(`datePresets.${p}`)}</option>
                ))}
              </select>
            </div>
            {hasActiveFilters && (
              <button
                type="button"
                onClick={resetFilters}
                title={t('clearFiltersBtn')}
                aria-label={t('clearFiltersBtn')}
                className="h-9 w-9 shrink-0 rounded-xl border border-input bg-muted/40 hover:bg-muted text-muted-foreground hover:text-foreground flex items-center justify-center cursor-pointer"
              >
                <X className="w-4 h-4" />
              </button>
            )}
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={loadAuditLogs}
              disabled={isLoading}
              className="h-9 px-3 gap-1.5 text-xs font-semibold rounded-xl border-border/80 shrink-0"
            >
              {isLoading ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <RefreshCw className="w-3.5 h-3.5" />}
              <span>{t('refreshBtn')}</span>
            </Button>
          </div>
        </div>

        {/* Custom Date Range Pickers */}
        {datePreset === 'custom' && (
          <div className="flex flex-wrap items-center gap-3 pt-2 border-t border-border/60">
            <div className="flex items-center gap-2">
              <span className="text-[11px] font-semibold text-muted-foreground">{t('filterDateFrom')}</span>
              <input
                type="date"
                value={dateFrom}
                onChange={(e) => {
                  setDateFrom(e.target.value);
                  setPage(1);
                }}
                dir="ltr"
                className="h-8 px-2.5 rounded-lg border border-input bg-background text-xs tabular-nums text-foreground focus:outline-none focus:border-primary"
              />
            </div>
            <div className="flex items-center gap-2">
              <span className="text-[11px] font-semibold text-muted-foreground">{t('filterDateTo')}</span>
              <input
                type="date"
                value={dateTo}
                onChange={(e) => {
                  setDateTo(e.target.value);
                  setPage(1);
                }}
                dir="ltr"
                className="h-8 px-2.5 rounded-lg border border-input bg-background text-xs tabular-nums text-foreground focus:outline-none focus:border-primary"
              />
            </div>
          </div>
        )}
      </div>

      {/* Error Alert Banner */}
      {errorMsg && (
        <div role="alert" className="p-3.5 rounded-2xl border border-destructive/30 bg-destructive/10 text-destructive text-xs font-semibold flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-2">
            <AlertCircle className="w-4 h-4 shrink-0" />
            <span>{errorMsg}</span>
          </div>
          <div className="flex items-center gap-2">
            {!getAuthToken() && (
              <Button
                type="button"
                size="sm"
                onClick={() => window.dispatchEvent(new CustomEvent('zilox_require_relogin'))}
                className="h-7 px-3 text-[11px]"
              >
                {t('reloginBtn')}
              </Button>
            )}
            <Button type="button" variant="outline" size="sm" onClick={loadAuditLogs} className="h-7 px-2.5 text-[11px]">
              {t('refreshBtn')}
            </Button>
          </div>
        </div>
      )}

      {/* Executive Audit Table */}
      <div className="bg-card border border-border rounded-2xl shadow-2xs overflow-hidden">
        <div className="overflow-x-auto">
          <table className="w-full text-xs text-start border-collapse">
            <thead>
              <tr className="bg-muted/60 border-b border-border text-muted-foreground font-bold text-[11px]">
                <th className="py-3 px-4 text-start whitespace-nowrap">{t('colTimestamp')}</th>
                <th className="py-3 px-4 text-start whitespace-nowrap">{t('colEmployee')}</th>
                <th className="py-3 px-4 text-start whitespace-nowrap">{t('colAction')}</th>
                <th className="py-3 px-4 text-start whitespace-nowrap">{t('colEntity')}</th>
                <th className="py-3 px-4 text-start">{t('colChanges')}</th>
                <th className="py-3 px-4 text-center whitespace-nowrap">{t('colDetails')}</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border/60">
              {isLoading && entries.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-14 text-center text-muted-foreground">
                    <Loader2 className="w-6 h-6 animate-spin mx-auto text-primary" />
                  </td>
                </tr>
              ) : entries.length === 0 ? (
                <tr>
                  <td colSpan={6} className="py-14 text-center text-muted-foreground">
                    <Filter className="w-8 h-8 mx-auto mb-2 opacity-40" />
                    <p className="text-xs font-bold text-foreground m-0">{t('emptyTitle')}</p>
                    <span className="text-[11px] text-muted-foreground block mt-1">{t('emptySubtitle')}</span>
                  </td>
                </tr>
              ) : (
                entries.map(entry => {
                  const displayName = entry.employeeFullName || entry.userName || entry.userId;
                  const roleLabel = entry.employeeRole
                    ? (resolveDictLookup(lang, 'enumValues', entry.employeeRole) || entry.employeeRole)
                    : '';
                  const employeeSub = entry.employeeEmail || roleLabel || '';
                  const entityLabel = getEntityLabel(entry.entityName);
                  const entityRef = getHumanEntityReference(entry);
                  const diffRows = extractDiffFields(entry);
                  const businessDiffs = diffRows.filter(d => !d.isTechnicalId);
                  const previewSource = businessDiffs.length > 0 ? businessDiffs : diffRows;
                  const previewDiffs = previewSource.slice(0, 2);
                  const remainingCount = Math.max(0, previewSource.length - previewDiffs.length);
                  const isCopied = copiedId === entry.id;

                  const isCriticalAction =
                    entry.actionType === 'TENANT_SELECTIVE_RESET' ||
                    entry.actionType === 'BACKUP_RESTORE' ||
                    entry.actionType === 'PRIVACY_LOCK_CHANGED' ||
                    entry.actionType === 'ADMIN_ISSUED_PASSWORD_RESET' ||
                    entry.actionType === 'SUPPORT_SESSION_STARTED';

                  return (
                    <tr
                      key={entry.id}
                      onClick={() => {
                        setShowTechnicalMeta(false);
                        setInspectedEntry(entry);
                      }}
                      className={`hover:bg-muted/35 transition-colors align-middle cursor-pointer ${
                        isCriticalAction ? 'bg-rose-500/[0.04]' : ''
                      }`}
                    >
                      {/* Timestamp */}
                      <td className="py-3 px-4 whitespace-nowrap">
                        <div className="flex items-center gap-1.5 text-foreground">
                          <Clock className="w-3.5 h-3.5 text-muted-foreground shrink-0" />
                          <span dir="ltr" className="tabular-nums font-semibold text-xs">
                            {formatExplicitTimestamp(entry.createdAt)}
                          </span>
                        </div>
                        <span className="text-[11px] text-muted-foreground block mt-0.5 ps-5">
                          {formatRelativeTimeLabel(entry.createdAt, lang)}
                        </span>
                      </td>

                      {/* Employee */}
                      <td className="py-3 px-4 whitespace-nowrap">
                        <div className="flex items-center gap-2.5">
                          <div className="w-8 h-8 rounded-full bg-primary/10 text-primary border border-primary/20 flex items-center justify-center text-[11px] font-bold shrink-0">
                            {getInitials(displayName)}
                          </div>
                          <div className="min-w-0">
                            <div className="font-semibold text-foreground text-xs truncate max-w-[160px]">
                              <bdi dir="auto">{displayName}</bdi>
                            </div>
                            {employeeSub && (
                              <div className="text-[11px] text-muted-foreground truncate max-w-[160px]" dir="auto">
                                {employeeSub}
                              </div>
                            )}
                          </div>
                        </div>
                      </td>

                      {/* Semantic Action Badge */}
                      <td className="py-3 px-4 whitespace-nowrap">
                        <span className={`inline-flex items-center px-2.5 py-1 rounded-full text-[11px] font-bold ${getActionBadgeClass(entry.actionType)}`}>
                          {getActionLabel(entry.actionType)}
                        </span>
                      </td>

                      {/* Human Entity + Clickable Business Reference */}
                      <td className="py-3 px-4 whitespace-nowrap" onClick={(e) => e.stopPropagation()}>
                        <div className="font-semibold text-foreground text-xs">
                          {entityLabel}
                        </div>
                        <button
                          type="button"
                          onClick={() => void handleCopyRef(entry.id, entityRef.copyValue)}
                          title={t('copyRefTooltip')}
                          className="mt-1 inline-flex items-center gap-1.5 px-2 py-0.5 rounded-md bg-muted/70 hover:bg-muted border border-border/80 text-[11px] font-semibold text-primary cursor-pointer transition-colors"
                        >
                          <span dir="ltr" className="tabular-nums">{entityRef.label}</span>
                          {isCopied ? (
                            <Check className="w-3 h-3 text-emerald-600 shrink-0" />
                          ) : (
                            <Copy className="w-3 h-3 opacity-60 shrink-0" />
                          )}
                        </button>
                      </td>

                      {/* Compact 2-Diff Preview */}
                      <td className="py-3 px-4">
                        {diffRows.length === 0 ? (
                          <span className="text-[11px] text-muted-foreground">{t('noChanges')}</span>
                        ) : (
                          <div className="space-y-1.5">
                            <div className="flex flex-wrap items-center gap-1.5">
                              {previewDiffs.map(diff => (
                                <div
                                  key={diff.key}
                                  className="inline-flex items-center gap-1.5 px-2 py-1 rounded-lg bg-muted/50 border border-border/70 text-[11px] leading-none"
                                >
                                  <span className="font-semibold text-foreground/85">{diff.label}:</span>
                                  {diff.hasOld && (
                                    <span dir="ltr" className="px-1.5 py-0.5 rounded bg-rose-500/10 text-rose-700 dark:text-rose-300 tabular-nums font-medium">
                                      {diff.oldFormatted}
                                    </span>
                                  )}
                                  {diff.hasOld && diff.hasNew && (
                                    isAr
                                      ? <ArrowLeft className="w-3 h-3 text-muted-foreground shrink-0" />
                                      : <ArrowRight className="w-3 h-3 text-muted-foreground shrink-0" />
                                  )}
                                  {diff.hasNew && (
                                    <span dir="ltr" className="px-1.5 py-0.5 rounded bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 tabular-nums font-bold">
                                      {diff.newFormatted}
                                    </span>
                                  )}
                                </div>
                              ))}
                            </div>
                            {remainingCount > 0 && (
                              <button
                                type="button"
                                onClick={(e) => {
                                  e.stopPropagation();
                                  setShowTechnicalMeta(false);
                                  setInspectedEntry(entry);
                                }}
                                className="inline-flex items-center text-[11px] font-bold text-primary hover:underline cursor-pointer bg-transparent border-0 p-0"
                              >
                                {t('showMoreDiffsBtn').replace('{count}', String(previewSource.length))}
                              </button>
                            )}
                          </div>
                        )}
                      </td>

                      {/* Inspect Drawer Trigger */}
                      <td className="py-3 px-4 text-center whitespace-nowrap" onClick={(e) => e.stopPropagation()}>
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          onClick={() => {
                            setShowTechnicalMeta(false);
                            setInspectedEntry(entry);
                          }}
                          title={t('inspectDetailsBtn')}
                          aria-label={t('inspectDetailsBtn')}
                          className="h-8 w-8 p-0 rounded-lg text-muted-foreground hover:text-primary hover:bg-primary/10"
                        >
                          <Eye className="w-4 h-4" />
                        </Button>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>

        {/* Pagination */}
        <div className="px-4 py-3 border-t border-border bg-muted/30 flex items-center justify-between gap-3 text-xs">
          <span className="text-muted-foreground tabular-nums font-medium">
            {t('pageInfo')
              .replace('{page}', String(page))
              .replace('{totalPages}', String(totalPages))
              .replace('{totalCount}', formatLatinNumber(totalCount))}
          </span>

          <div className="flex items-center gap-2">
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={page <= 1 || isLoading}
              onClick={() => setPage(p => Math.max(1, p - 1))}
              className="h-8 px-3 text-xs font-semibold gap-1 rounded-lg"
            >
              {isAr ? <ChevronRight className="w-3.5 h-3.5" /> : <ChevronLeft className="w-3.5 h-3.5" />}
              <span>{t('prevBtn')}</span>
            </Button>
            <Button
              type="button"
              variant="outline"
              size="sm"
              disabled={page >= totalPages || isLoading}
              onClick={() => setPage(p => Math.min(totalPages, p + 1))}
              className="h-8 px-3 text-xs font-semibold gap-1 rounded-lg"
            >
              <span>{t('nextBtn')}</span>
              {isAr ? <ChevronLeft className="w-3.5 h-3.5" /> : <ChevronRight className="w-3.5 h-3.5" />}
            </Button>
          </div>
        </div>
      </div>

      {/* Slide-Over Inspection Drawer (Portal above topbar and view containers) */}
      {inspectedEntry && typeof document !== 'undefined' && createPortal(
        <div
          className="fixed inset-0 z-[120] bg-slate-950/50 backdrop-blur-[2px]"
          dir={isAr ? 'rtl' : 'ltr'}
          onClick={() => setInspectedEntry(null)}
        >
          <aside
            role="dialog"
            aria-modal="true"
            aria-label={t('drawer.title')}
            onClick={(e) => e.stopPropagation()}
            className={`fixed inset-y-0 ${isAr ? 'left-0 border-r' : 'right-0 border-l'} h-dvh w-full max-w-xl bg-card border-border shadow-2xl flex flex-col overflow-hidden`}
          >
            {/* Fixed Drawer Header */}
            <div className="shrink-0 px-6 py-4 border-b border-border flex items-start justify-between gap-3 bg-muted/30">
              <div className="space-y-1.5 min-w-0">
                <div className="flex items-center gap-2 flex-wrap">
                  <span className={`inline-flex items-center px-2.5 py-0.5 rounded-full text-[11px] font-bold ${getActionBadgeClass(inspectedEntry.actionType)}`}>
                    {getActionLabel(inspectedEntry.actionType)}
                  </span>
                  <span className="text-xs font-bold text-foreground">
                    {getEntityLabel(inspectedEntry.entityName)}
                  </span>
                  <span dir="ltr" className="px-2 py-0.5 rounded-md bg-muted border border-border text-[11px] font-semibold text-primary tabular-nums">
                    {getHumanEntityReference(inspectedEntry).label}
                  </span>
                </div>
                <h2 className="text-sm font-bold text-foreground m-0">{t('drawer.title')}</h2>
                <p className="text-[11px] text-muted-foreground m-0">{t('drawer.subtitle')}</p>
              </div>
              <button
                type="button"
                onClick={() => setInspectedEntry(null)}
                aria-label={t('drawer.closeBtn')}
                className="p-1.5 rounded-lg border border-border bg-background hover:bg-muted text-muted-foreground hover:text-foreground cursor-pointer shrink-0"
              >
                <X className="w-4 h-4" />
              </button>
            </div>

            {/* Scrollable Drawer Body */}
            <div className="flex-1 min-h-0 overflow-y-auto p-6 space-y-5">
              {/* Actor & Timestamp Summary Card */}
              <div className="rounded-xl border border-border bg-muted/25 p-4 flex flex-wrap items-center justify-between gap-3">
                <div className="flex items-center gap-3">
                  <div className="w-9 h-9 rounded-full bg-primary/10 text-primary border border-primary/20 flex items-center justify-center text-xs font-bold shrink-0">
                    {getInitials(inspectedEntry.employeeFullName || inspectedEntry.userName || inspectedEntry.userId)}
                  </div>
                  <div>
                    <div className="text-xs font-bold text-foreground">
                      <bdi dir="auto">{inspectedEntry.employeeFullName || inspectedEntry.userName || inspectedEntry.userId}</bdi>
                    </div>
                    {(inspectedEntry.employeeEmail || inspectedEntry.employeeRole) && (
                      <div className="text-[11px] text-muted-foreground">
                        {inspectedEntry.employeeEmail || (inspectedEntry.employeeRole ? (resolveDictLookup(lang, 'enumValues', inspectedEntry.employeeRole) || inspectedEntry.employeeRole) : '')}
                      </div>
                    )}
                  </div>
                </div>
                <div className="text-end">
                  <div dir="ltr" className="text-xs font-semibold text-foreground tabular-nums">
                    {formatExplicitTimestamp(inspectedEntry.createdAt)}
                  </div>
                  <div className="text-[11px] text-muted-foreground">
                    {formatRelativeTimeLabel(inspectedEntry.createdAt, lang)}
                  </div>
                </div>
              </div>

              {/* Full Before / After Comparison Table */}
              <div className="space-y-2.5">
                <h3 className="text-xs font-bold text-foreground m-0">{t('drawer.comparisonSection')}</h3>
                {inspectedDiffs.length === 0 ? (
                  <div className="rounded-xl border border-border bg-muted/20 p-4 text-center text-xs text-muted-foreground">
                    {t('drawer.emptyDiffHint')}
                  </div>
                ) : (
                  <div className="rounded-xl border border-border overflow-x-auto bg-background">
                    <table className="w-full text-xs border-collapse">
                      <thead>
                        <tr className="bg-muted/60 border-b border-border text-muted-foreground font-bold text-[11px]">
                          <th className="py-3 px-4 text-start">{t('drawer.fieldCol')}</th>
                          <th className="py-3 px-4 text-start">{t('drawer.beforeCol')}</th>
                          <th className="py-3 px-4 text-start">{t('drawer.afterCol')}</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-border/60">
                        {inspectedDiffs.map(row => (
                          <tr key={row.key} className="hover:bg-muted/20">
                            <td className="py-3 px-4 font-semibold text-foreground">{row.label}</td>
                            <td className="py-3 px-4">
                              {row.hasOld ? (
                                <span dir="ltr" className="inline-block px-2 py-0.5 rounded bg-rose-500/10 text-rose-700 dark:text-rose-300 tabular-nums">
                                  {row.oldFormatted}
                                </span>
                              ) : (
                                <span className="text-muted-foreground">—</span>
                              )}
                            </td>
                            <td className="py-3 px-4">
                              {row.hasNew ? (
                                <span dir="ltr" className="inline-block px-2 py-0.5 rounded bg-emerald-500/10 text-emerald-700 dark:text-emerald-300 tabular-nums font-bold">
                                  {row.newFormatted}
                                </span>
                              ) : (
                                <span className="text-muted-foreground">—</span>
                              )}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>

              {/* Technical Audit Metadata (Collapsed by default so managers see business language first) */}
              <div className="space-y-2.5">
                <button
                  type="button"
                  onClick={() => setShowTechnicalMeta(prev => !prev)}
                  className="text-xs font-semibold text-muted-foreground hover:text-foreground underline cursor-pointer bg-transparent border-0 p-0"
                >
                  {showTechnicalMeta ? t('drawer.hideTechnicalBtn') : t('drawer.showTechnicalBtn')}
                </button>
                {showTechnicalMeta && (
                  <div className="rounded-xl border border-border bg-muted/20 divide-y divide-border/60 text-xs">
                    <div className="px-4 py-2.5 flex items-center justify-between gap-2">
                      <span className="text-muted-foreground font-medium">{t('drawer.recordUuid')}</span>
                      <span dir="ltr" className="tabular-nums font-medium text-foreground select-all">{inspectedEntry.id}</span>
                    </div>
                    <div className="px-4 py-2.5 flex items-center justify-between gap-2">
                      <span className="text-muted-foreground font-medium">{t('drawer.userUuid')}</span>
                      <span dir="ltr" className="tabular-nums font-medium text-foreground select-all">{inspectedEntry.userId || '—'}</span>
                    </div>
                    <div className="px-4 py-2.5 flex items-center justify-between gap-2">
                      <span className="text-muted-foreground font-medium">{t('drawer.entityTable')}</span>
                      <span dir="ltr" className="font-medium text-foreground">{inspectedEntry.entityName}</span>
                    </div>
                    <div className="px-4 py-2.5 flex items-center justify-between gap-2">
                      <span className="text-muted-foreground font-medium">{t('drawer.entityUuid')}</span>
                      <span dir="ltr" className="tabular-nums font-medium text-foreground select-all">{inspectedEntry.entityId}</span>
                    </div>
                    <div className="px-4 py-2.5 flex items-center justify-between gap-2">
                      <span className="text-muted-foreground font-medium">{t('drawer.ipAddress')}</span>
                      <span dir="ltr" className="tabular-nums font-medium text-foreground">{inspectedEntry.ipAddress || '—'}</span>
                    </div>
                  </div>
                )}
              </div>
            </div>

            {/* Pinned Drawer Footer */}
            <div className="shrink-0 border-t border-border bg-muted/20 p-4 flex justify-end">
              <Button
                type="button"
                variant="outline"
                onClick={() => setInspectedEntry(null)}
                className="h-9 px-5 text-xs font-semibold rounded-xl"
              >
                {t('drawer.closeBtn')}
              </Button>
            </div>
          </aside>
        </div>,
        document.body
      )}
    </div>
  );
}
