import { getAuthToken, isUuid } from './purchasesService';
import { getTranslation } from '../lib/i18n';

export type TreasuryAccountType = 'Cashbox' | 'BankAccount' | 'DigitalWallet';
export type TreasuryAccountSubtype = 'CASH' | 'ZAINCASH' | 'QICARD' | 'BANK';

export interface TreasuryAccountRecord {
  id: string;
  code: string;
  name: string;
  nameAr?: string;
  nameEn?: string;
  accountType: TreasuryAccountType;
  accountSubtype?: TreasuryAccountSubtype;
  currency: string;
  currentBalance: number;
  walletOrAccountNumber?: string | null;
  isDefaultPos?: boolean;
  notes?: string | null;
  isActive: boolean;
  createdAt?: string;
  updatedAt?: string;
}

export type TreasuryVoucherPartyType = 'Customer' | 'Supplier' | 'General';

export interface TreasuryVoucherRecord {
  id: string;
  cashBoxId: string;
  cashBoxName: string;
  cashBoxCode: string;
  accountType: TreasuryAccountType;
  currency: string;
  transactionType: 'RECEIPT' | 'PAYMENT' | 'TRANSFER_OUT' | 'TRANSFER_IN' | 'REFUND' | string;
  amount: number;
  balanceAfter: number;
  referenceNumber: string;
  partyName: string;
  partyType?: TreasuryVoucherPartyType;
  customerId?: string | null;
  supplierId?: string | null;
  voucherDate: string;
  notes: string;
  createdBy?: string | null;
  createdAt: string;
}

export interface CreateTreasuryVoucherInput {
  accountId: string;
  amount: number;
  partyType?: TreasuryVoucherPartyType;
  customerId?: string | null;
  supplierId?: string | null;
  partyName?: string;
  reference?: string;
  notes?: string;
  voucherDate?: string;
}

export interface VoucherCustomerOption {
  id: string;
  code: string;
  name: string;
  phone: string;
  creditLimit: number;
  currentBalance: number;
  isDefaultCashCustomer?: boolean;
}

export interface VoucherSupplierOption {
  id: string;
  code: string;
  companyName: string;
  phone: string;
  currentBalance: number;
}

export interface CustomerLedgerResponse {
  customer: {
    id: string;
    code: string;
    name: string;
    phone: string;
    creditLimit: number;
    currentBalance: number;
  };
  ledgerEntries: Array<{
    id: string;
    customerId: string;
    transactionType: string;
    referenceId?: string | null;
    referenceNumber: string;
    debit: number;
    credit: number;
    runningBalance: number;
    notes: string;
    createdAt: string;
  }>;
  creditInvoices: Array<{
    id: string;
    invoiceNumber: string;
    totalAmount: number;
    paymentMethod: string;
    paymentStatus: string;
    createdAt: string;
  }>;
}

export interface TreasuryTransferInput {
  fromAccountId: string;
  toAccountId: string;
  amount: number;
  reference?: string;
  notes?: string;
  voucherDate?: string;
}

export interface UpsertTreasuryAccountInput {
  name: string;
  accountType: TreasuryAccountType | TreasuryAccountSubtype;
  currency?: string;
  openingBalance?: number;
  initialBalance?: number;
  code?: string;
  walletOrAccountNumber?: string;
  isDefaultPos?: boolean;
  notes?: string;
  branchId?: string | null;
}

function authHeaders(): Record<string, string> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  const token = getAuthToken();
  if (token) headers['Authorization'] = `Bearer ${token}`;
  return headers;
}

function notifyTreasuryUpdated(): void {
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new CustomEvent('erp_treasury_updated'));
  }
}

export function normalizeAccountSubtype(
  rawSubtype?: string | null,
  rawType?: string | null,
  code?: string | null,
  name?: string | null
): TreasuryAccountSubtype {
  const sub = (rawSubtype || '').trim().toUpperCase();
  if (sub === 'CASH' || sub === 'ZAINCASH' || sub === 'QICARD' || sub === 'BANK') {
    return sub;
  }
  const typeVal = (rawType || '').trim().toUpperCase();
  if (typeVal === 'CASH' || typeVal === 'ZAINCASH' || typeVal === 'QICARD' || typeVal === 'BANK') {
    return typeVal;
  }
  const c = (code || '').toUpperCase();
  const n = (name || '').toLowerCase();
  if (c.startsWith('QI') || n.includes('qi') || n.includes('كي كارد') || n.includes('ماستر')) {
    return 'QICARD';
  }
  if (typeVal === 'DIGITALWALLET' || typeVal === 'WALLET' || c.startsWith('WAL') || n.includes('زين') || n.includes('zain') || n.includes('محفظ')) {
    return 'ZAINCASH';
  }
  if (typeVal === 'BANKACCOUNT' || c.startsWith('BNK') || c.startsWith('BANK') || n.includes('مصرف') || n.includes('بنك') || n.includes('bank')) {
    return 'BANK';
  }
  return 'CASH';
}

export function normalizeAccountType(raw?: string | null, code?: string | null, name?: string | null): TreasuryAccountType {
  const val = (raw || '').trim().toLowerCase();
  if (val === 'bankaccount' || val === 'bank' || val === 'qicard') return 'BankAccount';
  if (val === 'digitalwallet' || val === 'wallet' || val === 'zaincash') return 'DigitalWallet';
  if (val === 'cashbox' || val === 'cash') return 'Cashbox';

  const c = (code || '').toUpperCase();
  const n = (name || '').toLowerCase();
  if (c.startsWith('BNK') || c.startsWith('BANK') || c.startsWith('QI') || c === 'ACC-02' || c === 'ACC-03' || n.includes('bank') || n.includes('بنك') || n.includes('مصرف') || n.includes('كي كارد')) {
    return 'BankAccount';
  }
  if (c.startsWith('WAL') || c === 'ACC-04' || n.includes('wallet') || n.includes('zain') || n.includes('محفظ') || n.includes('زين كاش')) {
    return 'DigitalWallet';
  }
  return 'Cashbox';
}

export function formatTreasuryErrorMessage(err: any, lang: string): string {
  const raw = String(err?.errorCode || err?.message || '').trim();
  const code =
    err instanceof TypeError || raw.toLowerCase().includes('failed to fetch') || raw.toLowerCase().includes('network')
      ? 'ERR_NETWORK'
      : raw || 'ERR_UNKNOWN';

  const candidates = [
    `errors.ERR.BRANCH.${code}`,
    `errors.ERR.TREASURY.${code}`,
    `errors.ERR.EXPENSES.${code}`,
    `errors.ERR.PURCHASES.${code}`,
    `errors.ERR.RECURRING.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.COMMON.${code}`
  ];
  for (const key of candidates) {
    const translated = getTranslation(lang, key, '');
    if (translated) return translated;
  }
  return getTranslation(lang, 'errors.ERR.COMMON.ERR_UNKNOWN');
}

/** One row of GET /api/treasury/accounts, as the server sends it. */
interface ServerAccountRow {
  id: string;
  code?: string | null;
  name?: string | null;
  accountType?: string | null;
  accountSubtype?: string | null;
  currency?: string | null;
  currentBalance?: number | string | null;
  walletOrAccountNumber?: string | null;
  isDefaultPos?: boolean | null;
  notes?: string | null;
  isActive?: boolean | null;
  createdAt?: string;
  updatedAt?: string;
}

function mapServerAccountRow(row: ServerAccountRow): TreasuryAccountRecord {
  return {
    id: String(row.id),
    code: String(row.code || ''),
    name: String(row.name || ''),
    accountType: normalizeAccountType(row.accountType, row.code, row.name),
    accountSubtype: normalizeAccountSubtype(row.accountSubtype, row.accountType, row.code, row.name),
    currency: String(row.currency || 'IQD'),
    currentBalance: Number(row.currentBalance),
    walletOrAccountNumber: row.walletOrAccountNumber ?? null,
    isDefaultPos: Boolean(row.isDefaultPos),
    notes: row.notes ?? null,
    isActive: row.isActive !== false,
    createdAt: row.createdAt,
    updatedAt: row.updatedAt
  };
}

/**
 * Active treasury accounts from the server only. Throws an Error whose message is an error code
 * on any failure, so callers show the error instead of local placeholder accounts.
 */
export async function fetchServerTreasuryAccounts(): Promise<TreasuryAccountRecord[]> {
  if (!getAuthToken()) {
    throw new Error('ERR_UNAUTHORIZED');
  }
  let res: Response;
  try {
    res = await fetch('/api/treasury/accounts?includeInactive=false', { headers: authHeaders() });
  } catch {
    throw new Error('ERR_NETWORK');
  }
  const body = await res.json().catch(() => null);
  if (!res.ok || !Array.isArray(body)) {
    throw new Error(body?.errorCode || 'ERR_TREASURY_ACCOUNTS_LOAD_FAILED');
  }
  return body.map(mapServerAccountRow);
}

/**
 * Sends one treasury request to the server. Throws an Error whose message is an error code:
 * ERR_UNAUTHORIZED without a session, ERR_NETWORK when the server cannot be reached, otherwise
 * the server's errorCode (or `fallbackCode`). Nothing is ever written locally.
 */
async function treasuryRequest<T>(url: string, init: RequestInit, fallbackCode: string): Promise<T | null> {
  if (!getAuthToken()) throw new Error('ERR_UNAUTHORIZED');
  let res: Response;
  try {
    res = await fetch(url, { ...init, headers: authHeaders() });
  } catch {
    throw new Error('ERR_NETWORK');
  }
  const json = (await res.json().catch(() => null)) as (T & { errorCode?: string }) | null;
  if (!res.ok) throw new Error(json?.errorCode || fallbackCode);
  return json;
}

/** One voucher row as GET /api/treasury/vouchers and the voucher POSTs send it. */
interface ServerVoucherRow {
  id: string;
  cashBoxId: string;
  cashBoxName?: string | null;
  cashBoxCode?: string | null;
  accountType?: string | null;
  currency?: string | null;
  transactionType?: string | null;
  amount: number | string;
  balanceAfter: number | string;
  referenceNumber?: string | null;
  partyName?: string | null;
  partyType?: string | null;
  customerId?: string | null;
  supplierId?: string | null;
  voucherDate?: string | null;
  notes?: string | null;
  createdBy?: string | null;
  createdAt?: string | null;
}

export async function fetchTreasuryAccountsList(includeInactive = false): Promise<TreasuryAccountRecord[]> {
  const rows = await treasuryRequest<ServerAccountRow[]>(
    `/api/treasury/accounts?includeInactive=${includeInactive ? 'true' : 'false'}`,
    {},
    'ERR_TREASURY_ACCOUNTS_LOAD_FAILED'
  );
  if (!Array.isArray(rows)) throw new Error('ERR_TREASURY_ACCOUNTS_LOAD_FAILED');
  return rows.map(mapServerAccountRow);
}

export async function fetchTreasuryVouchers(params?: {
  page?: number;
  pageSize?: number;
  type?: string;
  search?: string;
}): Promise<{ items: TreasuryVoucherRecord[]; totalCount: number }> {
  const qs = new URLSearchParams();
  if (params?.page) qs.set('page', String(params.page));
  if (params?.pageSize) qs.set('pageSize', String(params.pageSize));
  if (params?.type && params.type !== 'ALL') qs.set('type', params.type);
  if (params?.search?.trim()) qs.set('search', params.search.trim());

  const json = await treasuryRequest<{ items?: ServerVoucherRow[]; totalCount?: number }>(
    `/api/treasury/vouchers?${qs.toString()}`,
    {},
    'ERR_TREASURY_VOUCHERS_LOAD_FAILED'
  );
  if (!json || !Array.isArray(json.items)) throw new Error('ERR_TREASURY_VOUCHERS_LOAD_FAILED');
  return {
    items: json.items.map((tx: ServerVoucherRow) => ({
      id: String(tx.id),
      cashBoxId: String(tx.cashBoxId),
      cashBoxName: String(tx.cashBoxName || ''),
      cashBoxCode: String(tx.cashBoxCode || ''),
      accountType: normalizeAccountType(tx.accountType, tx.cashBoxCode, tx.cashBoxName),
      currency: String(tx.currency || 'IQD'),
      transactionType: String(tx.transactionType || 'PAYMENT'),
      amount: Number(tx.amount) || 0,
      balanceAfter: Number(tx.balanceAfter) || 0,
      referenceNumber: String(tx.referenceNumber || tx.id.slice(0, 8)),
      partyName: String(tx.partyName || ''),
      partyType: (tx.partyType as TreasuryVoucherPartyType) || (tx.customerId ? 'Customer' : tx.supplierId ? 'Supplier' : 'General'),
      customerId: tx.customerId ? String(tx.customerId) : null,
      supplierId: tx.supplierId ? String(tx.supplierId) : null,
      voucherDate: String(tx.voucherDate || tx.createdAt || new Date().toISOString()),
      notes: String(tx.notes || ''),
      createdBy: tx.createdBy ?? null,
      createdAt: String(tx.createdAt || new Date().toISOString())
    })),
    totalCount: Number(json.totalCount) || json.items.length
  };
}

function mapServerVoucher(v: ServerVoucherRow, transactionType: 'RECEIPT' | 'PAYMENT', defaultParty: TreasuryVoucherPartyType): TreasuryVoucherRecord {
  return {
    id: String(v.id),
    cashBoxId: String(v.cashBoxId),
    cashBoxName: String(v.cashBoxName || ''),
    cashBoxCode: String(v.cashBoxCode || ''),
    accountType: normalizeAccountType(v.accountType),
    currency: String(v.currency || 'IQD'),
    transactionType,
    amount: Number(v.amount),
    balanceAfter: Number(v.balanceAfter),
    referenceNumber: String(v.referenceNumber),
    partyName: String(v.partyName || ''),
    partyType: (v.partyType as TreasuryVoucherPartyType) || defaultParty,
    customerId: v.customerId ? String(v.customerId) : null,
    supplierId: v.supplierId ? String(v.supplierId) : null,
    voucherDate: String(v.voucherDate),
    notes: String(v.notes || ''),
    createdAt: String(v.createdAt)
  };
}

export async function createReceiptVoucher(input: CreateTreasuryVoucherInput): Promise<TreasuryVoucherRecord> {
  const amount = Math.round((Number(input.amount) || 0) * 10000) / 10000;
  if (amount <= 0) throw new Error('ERR_INVALID_AMOUNT');
  if (!input.accountId) throw new Error('ERR_TREASURY_ACCOUNT_REQUIRED');
  if (!isUuid(input.accountId)) throw new Error('ERR_TREASURY_ACCOUNT_NOT_FOUND');

  const json = await treasuryRequest<{ voucher?: ServerVoucherRow }>(
    '/api/treasury/vouchers/receipt',
    {
      method: 'POST',
      body: JSON.stringify({
        accountId: input.accountId,
        amount,
        partyType: input.partyType || (input.customerId ? 'Customer' : 'General'),
        customerId: input.customerId || null,
        partyName: input.partyName?.trim() || null,
        reference: input.reference?.trim() || null,
        notes: input.notes?.trim() || null,
        voucherDate: input.voucherDate ? new Date(input.voucherDate).toISOString() : null
      })
    },
    'ERR_TREASURY_VOUCHER_FAILED'
  );
  if (!json?.voucher) throw new Error('ERR_TREASURY_VOUCHER_FAILED');
  notifyTreasuryUpdated();
  return mapServerVoucher(json.voucher, 'RECEIPT', json.voucher.customerId ? 'Customer' : 'General');
}

export async function createPaymentVoucher(input: CreateTreasuryVoucherInput): Promise<TreasuryVoucherRecord> {
  const amount = Math.round((Number(input.amount) || 0) * 10000) / 10000;
  if (amount <= 0) throw new Error('ERR_INVALID_AMOUNT');
  if (!input.accountId) throw new Error('ERR_TREASURY_ACCOUNT_REQUIRED');
  if (!isUuid(input.accountId)) throw new Error('ERR_TREASURY_ACCOUNT_NOT_FOUND');

  const json = await treasuryRequest<{ voucher?: ServerVoucherRow }>(
    '/api/treasury/vouchers/payment',
    {
      method: 'POST',
      body: JSON.stringify({
        accountId: input.accountId,
        amount,
        partyType: input.partyType || (input.supplierId ? 'Supplier' : 'General'),
        supplierId: input.supplierId || null,
        partyName: input.partyName?.trim() || null,
        reference: input.reference?.trim() || null,
        notes: input.notes?.trim() || null,
        voucherDate: input.voucherDate ? new Date(input.voucherDate).toISOString() : null
      })
    },
    'ERR_TREASURY_VOUCHER_FAILED'
  );
  if (!json?.voucher) throw new Error('ERR_TREASURY_VOUCHER_FAILED');
  notifyTreasuryUpdated();
  return mapServerVoucher(json.voucher, 'PAYMENT', json.voucher.supplierId ? 'Supplier' : 'General');
}

export async function transferTreasuryFunds(input: TreasuryTransferInput): Promise<{ transferRef: string }> {
  const amount = Math.round((Number(input.amount) || 0) * 10000) / 10000;
  if (amount <= 0) throw new Error('ERR_INVALID_AMOUNT');
  if (!input.fromAccountId || !input.toAccountId) throw new Error('ERR_TREASURY_ACCOUNT_REQUIRED');
  if (input.fromAccountId === input.toAccountId) throw new Error('ERR_SAME_TREASURY_ACCOUNT');
  if (!isUuid(input.fromAccountId) || !isUuid(input.toAccountId)) throw new Error('ERR_TREASURY_ACCOUNT_NOT_FOUND');

  const json = await treasuryRequest<{ transferRef?: string }>(
    '/api/treasury/transfers',
    {
      method: 'POST',
      body: JSON.stringify({
        fromAccountId: input.fromAccountId,
        toAccountId: input.toAccountId,
        amount,
        reference: input.reference?.trim() || null,
        notes: input.notes?.trim() || null,
        voucherDate: input.voucherDate ? new Date(input.voucherDate).toISOString() : null
      })
    },
    'ERR_TREASURY_TRANSFER_FAILED'
  );
  if (!json?.transferRef) throw new Error('ERR_TREASURY_TRANSFER_FAILED');
  notifyTreasuryUpdated();
  return { transferRef: String(json.transferRef) };
}

export async function createTreasuryAccount(input: UpsertTreasuryAccountInput): Promise<TreasuryAccountRecord> {
  if (!input.name.trim()) throw new Error('ERR_TREASURY_ACCOUNT_NAME_REQUIRED');
  const rawBalance = input.openingBalance ?? input.initialBalance ?? 0;
  const openingBalance = Math.round((Number(rawBalance) || 0) * 10000) / 10000;
  if (openingBalance < 0) throw new Error('ERR_INVALID_OPENING_BALANCE');

  const token = getAuthToken();
  if (!token) throw new Error('ERR_TENANT_REQUIRED');

  let res: Response;
  try {
    res = await fetch('/api/treasury/accounts', {
      method: 'POST',
      headers: authHeaders(),
      body: JSON.stringify({
        name: input.name.trim(),
        accountType: input.accountType,
        currency: input.currency || 'IQD',
        openingBalance,
        code: input.code?.trim() || null,
        walletOrAccountNumber: input.walletOrAccountNumber?.trim() || null,
        isDefaultPos: Boolean(input.isDefaultPos),
        notes: input.notes?.trim() || null,
        branchId: input.branchId || null
      })
    });
  } catch {
    throw new Error('ERR_NETWORK');
  }

  const json = await res.json().catch(() => null);
  if (!res.ok) {
    throw new Error(json?.errorCode || 'ERR_TREASURY_ACCOUNT_SAVE_FAILED');
  }

  notifyTreasuryUpdated();
  return {
    id: String(json.id),
    code: String(json.code),
    name: String(json.name),
    accountType: normalizeAccountType(json.accountType, json.code, json.name),
    accountSubtype: normalizeAccountSubtype(json.accountSubtype, json.accountType, json.code, json.name),
    currency: String(json.currency || 'IQD'),
    currentBalance: Number(json.currentBalance) || 0,
    walletOrAccountNumber: json.walletOrAccountNumber ?? null,
    isDefaultPos: Boolean(json.isDefaultPos),
    notes: json.notes ?? null,
    isActive: json.isActive !== false
  };
}

export async function updateTreasuryAccount(
  id: string,
  input: {
    name: string;
    accountType: TreasuryAccountType | TreasuryAccountSubtype;
    currency?: string;
    isActive?: boolean;
    walletOrAccountNumber?: string;
    isDefaultPos?: boolean;
    notes?: string;
  }
): Promise<TreasuryAccountRecord> {
  if (!input.name.trim()) throw new Error('ERR_TREASURY_ACCOUNT_NAME_REQUIRED');

  const token = getAuthToken();
  if (!token) throw new Error('ERR_TENANT_REQUIRED');
  if (!isUuid(id)) throw new Error('ERR_TREASURY_ACCOUNT_NOT_FOUND');

  let res: Response;
  try {
    res = await fetch(`/api/treasury/accounts/${encodeURIComponent(id)}`, {
      method: 'PUT',
      headers: authHeaders(),
      body: JSON.stringify({
        name: input.name.trim(),
        accountType: input.accountType,
        currency: input.currency || 'IQD',
        isActive: input.isActive,
        walletOrAccountNumber: input.walletOrAccountNumber?.trim() || '',
        isDefaultPos: input.isDefaultPos,
        notes: input.notes?.trim() || ''
      })
    });
  } catch {
    throw new Error('ERR_NETWORK');
  }

  const json = await res.json().catch(() => null);
  if (!res.ok) {
    throw new Error(json?.errorCode || 'ERR_TREASURY_ACCOUNT_SAVE_FAILED');
  }

  notifyTreasuryUpdated();
  return {
    id: String(json.id),
    code: String(json.code),
    name: String(json.name),
    accountType: normalizeAccountType(json.accountType, json.code, json.name),
    accountSubtype: normalizeAccountSubtype(json.accountSubtype, json.accountType, json.code, json.name),
    currency: String(json.currency || 'IQD'),
    currentBalance: Number(json.currentBalance) || 0,
    walletOrAccountNumber: json.walletOrAccountNumber ?? null,
    isDefaultPos: Boolean(json.isDefaultPos),
    notes: json.notes ?? null,
    isActive: json.isActive !== false
  };
}

export async function toggleTreasuryAccountActive(id: string): Promise<void> {
  if (!isUuid(id)) throw new Error('ERR_TREASURY_ACCOUNT_NOT_FOUND');
  await treasuryRequest(
    `/api/treasury/accounts/${encodeURIComponent(id)}/toggle`,
    { method: 'PATCH' },
    'ERR_TREASURY_ACCOUNT_SAVE_FAILED'
  );
  notifyTreasuryUpdated();
}

export async function fetchVoucherCustomersList(): Promise<VoucherCustomerOption[]> {
  const token = getAuthToken();
  if (!token) return [];
  const res = await fetch('/api/customers', { headers: authHeaders() });
  const json = await res.json().catch(() => null);
  if (!res.ok) {
    throw new Error(json?.errorCode || 'ERR_LOAD_FAILED');
  }
  const rows = Array.isArray(json) ? json : [];
  return rows
    .filter((c: any) => !c.isDefaultCashCustomer)
    .map((c: any) => ({
      id: String(c.id),
      code: String(c.code || ''),
      name: String(c.name || ''),
      phone: String(c.phone || ''),
      creditLimit: Number(c.creditLimit) || 0,
      currentBalance: Number(c.currentBalance) || 0,
      isDefaultCashCustomer: Boolean(c.isDefaultCashCustomer)
    }));
}

export async function fetchVoucherSuppliersList(): Promise<VoucherSupplierOption[]> {
  const token = getAuthToken();
  if (!token) return [];
  const res = await fetch('/api/suppliers', { headers: authHeaders() });
  const json = await res.json().catch(() => null);
  if (!res.ok) {
    throw new Error(json?.errorCode || 'ERR_LOAD_FAILED');
  }
  const rows = Array.isArray(json) ? json : [];
  return rows.map((s: any) => ({
    id: String(s.id),
    code: String(s.code || ''),
    companyName: String(s.companyName || s.name || ''),
    phone: String(s.phone || ''),
    currentBalance: Number(s.currentBalance) || 0
  }));
}

export async function fetchCustomerLedgerApi(customerId: string): Promise<CustomerLedgerResponse> {
  const res = await fetch(`/api/customers/${encodeURIComponent(customerId)}/ledger`, {
    headers: authHeaders()
  });
  const json = await res.json().catch(() => null);
  if (!res.ok || !json?.customer) {
    throw new Error(json?.errorCode || 'ERR_LOAD_FAILED');
  }
  return {
    customer: {
      id: String(json.customer.id),
      code: String(json.customer.code || ''),
      name: String(json.customer.name || ''),
      phone: String(json.customer.phone || ''),
      creditLimit: Number(json.customer.creditLimit) || 0,
      currentBalance: Number(json.customer.currentBalance) || 0
    },
    ledgerEntries: Array.isArray(json.ledgerEntries)
      ? json.ledgerEntries.map((l: any) => ({
          id: String(l.id),
          customerId: String(l.customerId),
          transactionType: String(l.transactionType || 'RECEIPT_VOUCHER'),
          referenceId: l.referenceId ? String(l.referenceId) : null,
          referenceNumber: String(l.referenceNumber || ''),
          debit: Number(l.debit) || 0,
          credit: Number(l.credit) || 0,
          runningBalance: Number(l.runningBalance) || 0,
          notes: String(l.notes || ''),
          createdAt: String(l.createdAt || '')
        }))
      : [],
    creditInvoices: Array.isArray(json.creditInvoices)
      ? json.creditInvoices.map((inv: any) => ({
          id: String(inv.id),
          invoiceNumber: String(inv.invoiceNumber || ''),
          totalAmount: Number(inv.totalAmount) || 0,
          paymentMethod: String(inv.paymentMethod || ''),
          paymentStatus: String(inv.paymentStatus || ''),
          createdAt: String(inv.createdAt || '')
        }))
      : []
  };
}
