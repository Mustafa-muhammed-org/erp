import React, { useState, useEffect, useCallback } from 'react';
import { 
  RotateCcw, 
  Plus, 
  Search, 
  CheckCircle2, 
  Clock, 
  Eye, 
  AlertCircle, 
  X, 
  FileText, 
  Building2
} from '@/components/shared/icons';
import { useSettings } from '../../context/settings-context';
import { getTranslation } from '../../lib/i18n';
import {
  fetchTreasuryAccountsList,
  formatTreasuryErrorMessage,
  TreasuryAccountRecord
} from '../../services/treasuryService';
import {
  approvePurchaseReturn,
  createPurchaseReturn,
  fetchPurchaseReturns,
  fetchReturnableBills,
  fetchReturnableItems,
  fetchReturnWarehouses,
  formatPurchaseReturnError,
  PurchaseReturnRecord,
  PurchaseReturnRefundMethod,
  ReturnableBillOption,
  ReturnWarehouseOption
} from '../../services/purchaseReturnsService';
import { StatusBadge } from '../ui/StatusBadge';
import { EmptyState } from '../ui/EmptyState';
import { ModalBackdropPortal } from '../ui/dialog';

interface PurchaseReturnsViewProps {
  lang: 'en' | 'ar';
}

type StatusFilter = 'ALL' | 'DRAFT' | 'COMPLETED';

interface ReturnFormItem {
  purchaseBillItemId: string;
  productId: string;
  productName: string;
  productSku: string;
  purchasedQty: number;
  previouslyReturnedQty: number;
  availableQty: number;
  returnQty: number;
  unitCost: number;
  reason: string;
}

export default function PurchaseReturnsView({ lang }: PurchaseReturnsViewProps) {
  const isAr = lang === 'ar';
  const { formatMoney } = useSettings();
  const errorText = (code: string) => getTranslation(lang, `errors.ERR.PURCHASES.${code}`);

  const [returns, setReturns] = useState<PurchaseReturnRecord[]>([]);
  const [returnsLoading, setReturnsLoading] = useState(true);
  const [returnsError, setReturnsError] = useState('');
  const [bills, setBills] = useState<ReturnableBillOption[]>([]);
  const [warehouses, setWarehouses] = useState<ReturnWarehouseOption[]>([]);
  const [treasuryAccounts, setTreasuryAccounts] = useState<TreasuryAccountRecord[]>([]);
  const [accountsError, setAccountsError] = useState('');

  useEffect(() => {
    let cancelled = false;
    fetchTreasuryAccountsList(false)
      .then(rows => {
        if (cancelled) return;
        setTreasuryAccounts(rows);
        setAccountsError('');
      })
      .catch(err => {
        if (cancelled) return;
        setTreasuryAccounts([]);
        setAccountsError(formatTreasuryErrorMessage(err, lang));
      });
    return () => {
      cancelled = true;
    };
  }, [lang]);

  const loadReturns = useCallback(async () => {
    setReturnsLoading(true);
    try {
      const rows = await fetchPurchaseReturns();
      setReturns(rows);
      setReturnsError('');
    } catch (err) {
      setReturns([]);
      setReturnsError(formatPurchaseReturnError(err, lang));
    } finally {
      setReturnsLoading(false);
    }
  }, [lang]);

  useEffect(() => {
    void loadReturns();
  }, [loadReturns]);

  const [searchQuery, setSearchQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('ALL');

  const [toastMsg, setToastMsg] = useState('');
  const showToast = (msg: string) => {
    setToastMsg(msg);
    setTimeout(() => setToastMsg(''), 3500);
  };

  // Modals
  const [isCreateModalOpen, setIsCreateModalOpen] = useState(false);
  const [selectedReturn, setSelectedReturn] = useState<PurchaseReturnRecord | null>(null);
  const [returnToApprove, setReturnToApprove] = useState<PurchaseReturnRecord | null>(null);

  // Form State
  const [selectedBillId, setSelectedBillId] = useState('');
  const [selectedWarehouseId, setSelectedWarehouseId] = useState('');
  const [selectedAccountId, setSelectedAccountId] = useState('');
  const [refundMethod, setRefundMethod] = useState<PurchaseReturnRefundMethod>('SUPPLIER_CREDIT');
  const [notes, setNotes] = useState('');
  const [returnItems, setReturnItems] = useState<ReturnFormItem[]>([]);
  const [formError, setFormError] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [approveError, setApproveError] = useState('');
  const [approving, setApproving] = useState(false);

  // Load the returnable lines (with the server's cost) when a purchase bill is selected
  const handleBillSelect = useCallback(async (billId: string, billOptions: ReturnableBillOption[]) => {
    setSelectedBillId(billId);
    setReturnItems([]);
    setFormError('');
    const bill = billOptions.find(b => b.id === billId);
    if (!bill) return;
    if (bill.targetWarehouseId) {
      setSelectedWarehouseId(bill.targetWarehouseId);
    }
    try {
      const rows = await fetchReturnableItems(bill.id);
      setReturnItems(rows
        .filter(it => it.availableToReturnQuantity > 0)
        .map(it => ({
          purchaseBillItemId: it.purchaseBillItemId,
          productId: it.productId,
          productName: it.productName,
          productSku: it.productSku,
          purchasedQty: it.purchasedQuantity,
          previouslyReturnedQty: it.previouslyReturnedQuantity,
          availableQty: it.availableToReturnQuantity,
          returnQty: 0,
          unitCost: it.unitCost,
          reason: 'Damaged'
        })));
    } catch (err) {
      setFormError(formatPurchaseReturnError(err, lang));
    }
  }, [lang]);

  const openCreateModal = async () => {
    setIsCreateModalOpen(true);
    setFormError('');
    setNotes('');
    setRefundMethod('SUPPLIER_CREDIT');
    setSelectedBillId('');
    setReturnItems([]);
    setSelectedAccountId(treasuryAccounts[0]?.id ?? '');
    try {
      const [billRows, warehouseRows] = await Promise.all([fetchReturnableBills(), fetchReturnWarehouses()]);
      setBills(billRows);
      setWarehouses(warehouseRows);
      setSelectedWarehouseId(warehouseRows[0]?.id ?? '');
      if (billRows.length > 0) {
        await handleBillSelect(billRows[0].id, billRows);
      }
    } catch (err) {
      setBills([]);
      setWarehouses([]);
      setFormError(formatPurchaseReturnError(err, lang));
    }
  };

  // KPIs (server records only)
  const totalReturnsCount = returns.length;
  const completedReturns = returns.filter(r => r.status === 'COMPLETED');
  const totalApprovedAmount = completedReturns.reduce((sum, r) => sum + r.totalAmount, 0);
  const pendingCount = returns.filter(r => r.status === 'DRAFT').length;
  const supplierCredits = completedReturns.filter(r => r.refundMethod === 'SUPPLIER_CREDIT').reduce((sum, r) => sum + r.totalAmount, 0);

  // Filtered
  const filteredReturns = returns.filter(r => {
    const term = searchQuery.toLowerCase().trim();
    const matchesSearch = !term ||
      r.returnNumber.toLowerCase().includes(term) ||
      r.supplierName.toLowerCase().includes(term) ||
      r.originalBillNumber.toLowerCase().includes(term);

    const matchesStatus = statusFilter === 'ALL' || r.status === statusFilter;

    return matchesSearch && matchesStatus;
  });

  // Preview only: the server recomputes every line from the bill's cost.
  const formTotalAmount = returnItems.reduce((sum, it) => sum + (it.returnQty * it.unitCost), 0);

  // Create Return
  const handleCreateReturn = async (e: React.FormEvent) => {
    e.preventDefault();
    if (submitting) return;
    setFormError('');

    if (!selectedBillId) {
      setFormError(errorText('ERR_PURCHASE_BILL_NOT_FOUND'));
      return;
    }
    const validItems = returnItems.filter(it => it.returnQty !== 0);
    if (validItems.length === 0) {
      setFormError(errorText('ERR_RETURN_EMPTY_ITEMS'));
      return;
    }
    for (const it of validItems) {
      if (!Number.isInteger(it.returnQty) || it.returnQty < 0) {
        setFormError(errorText('ERR_RETURN_QTY_MUST_BE_WHOLE'));
        return;
      }
      if (it.returnQty > it.availableQty) {
        setFormError(errorText('ERR_RETURN_QTY_EXCEEDS_PURCHASED'));
        return;
      }
    }
    if (refundMethod === 'CASH_REFUND' && !selectedAccountId) {
      setFormError(errorText('ERR_RETURN_CASHBOX_REQUIRED'));
      return;
    }

    setSubmitting(true);
    try {
      await createPurchaseReturn({
        originalBillId: selectedBillId,
        warehouseId: selectedWarehouseId,
        refundMethod,
        cashBoxId: refundMethod === 'CASH_REFUND' ? selectedAccountId : undefined,
        notes: notes.trim() || undefined,
        items: validItems.map(it => ({
          purchaseBillItemId: it.purchaseBillItemId,
          productId: it.productId,
          returnQuantity: it.returnQty,
          reason: it.reason
        }))
      });
      setIsCreateModalOpen(false);
      setNotes('');
      showToast(getTranslation(lang, 'purchaseReturns.createSuccess'));
      await loadReturns();
    } catch (err) {
      setFormError(formatPurchaseReturnError(err, lang));
    } finally {
      setSubmitting(false);
    }
  };

  // Approve Return
  const handleConfirmApprove = async () => {
    if (!returnToApprove || approving) return;
    setApproving(true);
    setApproveError('');
    try {
      await approvePurchaseReturn(returnToApprove.id);
      setReturnToApprove(null);
      showToast(getTranslation(lang, 'purchaseReturns.approveSuccess'));
      await loadReturns();
    } catch (err) {
      setApproveError(formatPurchaseReturnError(err, lang));
    } finally {
      setApproving(false);
    }
  };

  return (
    <div className="view-content-wrapper fade-in" dir={isAr ? 'rtl' : 'ltr'}>
      {toastMsg && (
        <div className="toast-banner glass-panel" style={{ position: 'fixed', bottom: '24px', left: isAr ? 'auto' : '24px', right: isAr ? '24px' : 'auto', zIndex: 9999 }}>
          <CheckCircle2 size={16} className="green-text" />
          <span>{toastMsg}</span>
        </div>
      )}

      {/* Header */}
      <div className="module-header-clean">
        <div className="module-context-box">
          <p className="module-context-subtitle">
            <RotateCcw size={16} style={{ color: 'var(--primary)' }} />
            <span>{getTranslation(lang, 'purchaseReturns.subtitle')}</span>
          </p>
        </div>

        <div className="module-actions-wrap">
          <button 
            type="button" 
            className="btn-clean-primary"
            onClick={() => { void openCreateModal(); }}
          >
            <Plus size={15} />
            <span>{getTranslation(lang, 'purchaseReturns.newReturn')}</span>
          </button>
        </div>
      </div>

      {/* 4 KPI Cards */}
      <div className="module-kpi-grid">
        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'purchaseReturns.completed')}</span>
            <div className="module-kpi-value font-mono" style={{ color: '#ef4444' }}>
              {formatMoney(totalApprovedAmount)}
            </div>
          </div>
          <div className="module-kpi-icon rose">
            <RotateCcw size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'purchaseReturns.supplierCredit')}</span>
            <div className="module-kpi-value font-mono" style={{ color: '#16a34a' }}>
              {formatMoney(supplierCredits)}
            </div>
          </div>
          <div className="module-kpi-icon emerald">
            <Building2 size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'purchaseReturns.draft')}</span>
            <div className="module-kpi-value">
              {pendingCount} <span className="kpi-sub-unit">{getTranslation(lang, 'purchaseReturns.returnNumber')}</span>
            </div>
          </div>
          <div className="module-kpi-icon amber">
            <Clock size={20} />
          </div>
        </div>

        <div className="module-kpi-card">
          <div className="module-kpi-info">
            <span className="module-kpi-label">{getTranslation(lang, 'purchaseReturns.title')}</span>
            <div className="module-kpi-value">
              {totalReturnsCount} <span className="kpi-sub-unit">{getTranslation(lang, 'purchaseReturns.returnNumber')}</span>
            </div>
          </div>
          <div className="module-kpi-icon purple">
            <FileText size={20} />
          </div>
        </div>
      </div>

      {/* Toolbar */}
      <div className="module-toolbar">
        <div className="module-search-box">
          <Search size={16} />
          <input 
            type="text" 
            placeholder={getTranslation(lang, 'purchaseReturns.searchPlaceholder')}
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>

        <div className="module-filter-pills">
          {([
            { id: 'ALL', label: getTranslation(lang, 'purchaseReturns.filterAll') },
            { id: 'DRAFT', label: getTranslation(lang, 'purchaseReturns.filterDraft') },
            { id: 'COMPLETED', label: getTranslation(lang, 'purchaseReturns.filterApproved') }
          ] satisfies Array<{ id: StatusFilter; label: string }>).map(pill => (
            <button
              key={pill.id}
              type="button"
              className={`module-filter-pill ${statusFilter === pill.id ? 'active' : ''}`}
              onClick={() => setStatusFilter(pill.id)}
            >
              {pill.label}
            </button>
          ))}
        </div>
      </div>

      {returnsError && (
        <p role="alert" className="mb-3 flex items-center gap-1.5 text-sm font-semibold text-destructive">
          <AlertCircle size={15} className="shrink-0" />
          <span>{returnsError}</span>
        </p>
      )}

      {/* Table */}
      <div className="panel-clean">
        <div className="table-responsive">
          <table className="table-clean">
            <thead>
              <tr>
                <th>{getTranslation(lang, 'purchaseReturns.returnNumber')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.originalBill')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.supplier')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.warehouse')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.totalAmount')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.refundMethod')}</th>
                <th>{getTranslation(lang, 'purchaseReturns.status')}</th>
                <th style={{ textAlign: 'center' }}>{getTranslation(lang, 'expenses.actions')}</th>
              </tr>
            </thead>
            <tbody>
              {returnsLoading || returnsError ? null : filteredReturns.length === 0 ? (
                <tr>
                  <td colSpan={8} className="p-0">
                    <EmptyState
                      lang={lang}
                      icon={<RotateCcw size={22} />}
                      title={getTranslation(lang, 'purchaseReturns.noReturnsFound')}
                    />
                  </td>
                </tr>
              ) : (
                filteredReturns.map(r => (
                  <tr key={r.id}>
                    <td className="font-mono font-bold text-primary" dir="ltr">
                      {r.returnNumber}
                    </td>
                    <td className="font-mono text-xs text-muted-foreground" dir="ltr">
                      {r.originalBillNumber}
                    </td>
                    <td>
                      <span className="font-semibold text-foreground" dir="auto">{r.supplierName}</span>
                    </td>
                    <td className="text-xs text-muted-foreground" dir="auto">
                      {r.warehouseName || r.warehouseId}
                    </td>
                    <td className="font-bold text-destructive font-mono tabular-nums" dir="ltr">
                      {formatMoney(r.totalAmount)}
                    </td>
                    <td>
                      <StatusBadge
                        tone={r.refundMethod === 'SUPPLIER_CREDIT' ? 'emerald' : 'indigo'}
                        label={
                          r.refundMethod === 'SUPPLIER_CREDIT'
                            ? getTranslation(lang, 'purchaseReturns.supplierCredit')
                            : getTranslation(lang, 'purchaseReturns.cashRefund')
                        }
                      />
                    </td>
                    <td>
                      <StatusBadge
                        tone={r.status === 'COMPLETED' ? 'emerald' : 'amber'}
                        dot
                        label={r.status === 'COMPLETED' ? getTranslation(lang, 'purchaseReturns.completed') : getTranslation(lang, 'purchaseReturns.draft')}
                      />
                    </td>
                    <td className="text-center">
                      <div className="inline-flex items-center gap-1.5">
                        <button
                          type="button"
                          className="btn-clean-secondary py-1 px-2 text-xs"
                          onClick={() => setSelectedReturn(r)}
                        >
                          <Eye size={13} />
                        </button>
                        {r.status === 'DRAFT' && (
                          <button
                            type="button"
                            className="btn-clean-success py-1 px-2.5 text-[11px]"
                            onClick={() => { setApproveError(''); setReturnToApprove(r); }}
                          >
                            <CheckCircle2 size={12} />
                            <span>{getTranslation(lang, 'purchaseReturns.approve')}</span>
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>

      {/* Modal: New Purchase Return */}
      {isCreateModalOpen && (
        <ModalBackdropPortal onClose={() => setIsCreateModalOpen(false)} dir={isAr ? 'rtl' : 'ltr'}>
          <div 
            className="modal-content glass-panel" 
            style={{ maxWidth: '820px', width: '95%', maxHeight: '90vh', overflowY: 'auto', borderRadius: '16px', padding: '24px' }} 
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '18px' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                <div style={{ width: '36px', height: '36px', borderRadius: '10px', background: 'rgba(239, 68, 68, 0.1)', color: '#ef4444', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                  <RotateCcw size={20} />
                </div>
                <h3 style={{ margin: 0, fontSize: '17px', fontWeight: 700 }}>{getTranslation(lang, 'purchaseReturns.newReturn')}</h3>
              </div>
              <button type="button" onClick={() => setIsCreateModalOpen(false)} style={{ background: 'none', border: 'none', cursor: 'pointer', color: '#94a3b8' }}>
                <X size={18} />
              </button>
            </div>

            <form onSubmit={handleCreateReturn} style={{ display: 'flex', flexDirection: 'column', gap: '14px' }}>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '12px' }}>
                <div>
                  <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, marginBottom: '4px' }}>
                    {getTranslation(lang, 'purchaseReturns.originalBill')} *
                  </label>
                  <select 
                    className="select-clean"
                    value={selectedBillId}
                    onChange={e => { void handleBillSelect(e.target.value, bills); }}
                    required
                    style={{ width: '100%', padding: '8px 12px', borderRadius: '8px' }}
                  >
                    {bills.length === 0 ? (
                      <option value="">{getTranslation(lang, 'purchaseReturns.selectBill')}</option>
                    ) : (
                      bills.map(bill => (
                        <option key={bill.id} value={bill.id}>
                          {bill.billNumber} — {bill.supplierName}
                        </option>
                      ))
                    )}
                  </select>
                </div>

                <div>
                  <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, marginBottom: '4px' }}>
                    {getTranslation(lang, 'purchaseReturns.warehouse')} *
                  </label>
                  <select 
                    className="select-clean"
                    value={selectedWarehouseId}
                    onChange={e => setSelectedWarehouseId(e.target.value)}
                    required
                    style={{ width: '100%', padding: '8px 12px', borderRadius: '8px' }}
                  >
                    {warehouses.map(w => (
                      <option key={w.id} value={w.id}>{w.name}</option>
                    ))}
                  </select>
                </div>

                <div>
                  <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, marginBottom: '4px' }}>
                    {getTranslation(lang, 'purchaseReturns.refundMethod')}
                  </label>
                  <select 
                    className="select-clean"
                    value={refundMethod}
                    onChange={e => setRefundMethod(e.target.value === 'CASH_REFUND' ? 'CASH_REFUND' : 'SUPPLIER_CREDIT')}
                    style={{ width: '100%', padding: '8px 12px', borderRadius: '8px' }}
                  >
                    <option value="SUPPLIER_CREDIT">{getTranslation(lang, 'purchaseReturns.supplierCredit')}</option>
                    <option value="CASH_REFUND">{getTranslation(lang, 'purchaseReturns.cashRefund')}</option>
                  </select>
                </div>
              </div>

              {refundMethod === 'CASH_REFUND' && (
                <div>
                  <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, marginBottom: '4px' }}>
                    {getTranslation(lang, 'expenses.cashBox')}
                  </label>
                  <select 
                    className="select-clean"
                    value={selectedAccountId}
                    onChange={e => setSelectedAccountId(e.target.value)}
                    style={{ width: '100%', padding: '8px 12px', borderRadius: '8px' }}
                  >
                    <option value="">{getTranslation(lang, 'expenses.cashBox')}</option>
                    {treasuryAccounts.map(a => (
                      <option key={a.id} value={a.id}>{a.name} ({a.currency})</option>
                    ))}
                  </select>
                  {accountsError && (
                    <p role="alert" className="mt-1 flex items-center gap-1.5 text-xs font-semibold text-destructive">
                      <AlertCircle size={13} className="shrink-0" />
                      <span>{accountsError}</span>
                    </p>
                  )}
                </div>
              )}

              {/* Items Section */}
              <div className="border border-border rounded-xl p-3.5 bg-muted/40">
                <span className="block text-xs font-bold text-foreground mb-2.5">
                  {getTranslation(lang, 'purchaseReturns.title')} ({returnItems.length})
                </span>

                <div className="table-responsive">
                  <table className="table-clean" style={{ fontSize: '12px' }}>
                    <thead>
                      <tr>
                        <th>{getTranslation(lang, 'purchaseReturns.product')}</th>
                        <th>{getTranslation(lang, 'purchaseReturns.purchasedQty')}</th>
                        <th>{getTranslation(lang, 'purchaseReturns.availableToReturn')}</th>
                        <th>{getTranslation(lang, 'purchaseReturns.returnQty')}</th>
                        <th>{getTranslation(lang, 'quotations.unitPrice')}</th>
                        <th>{getTranslation(lang, 'purchaseReturns.reason')}</th>
                        <th>{getTranslation(lang, 'quotations.lineTotal')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {returnItems.map((it, idx) => (
                        <tr key={it.purchaseBillItemId}>
                          <td>
                            <span style={{ fontWeight: 600 }}>{it.productName}</span>
                            {it.productSku && (
                              <span className="block text-[11px] font-mono text-muted-foreground" dir="ltr">{it.productSku}</span>
                            )}
                          </td>
                          <td style={{ fontFamily: 'monospace', fontWeight: 700 }}>
                            {it.purchasedQty}
                          </td>
                          <td className="font-mono tabular-nums" dir="ltr">
                            {it.availableQty}
                          </td>
                          <td>
                            <input 
                              type="number"
                              min="0"
                              step="1"
                              max={it.availableQty}
                              value={it.returnQty}
                              onChange={e => {
                                const value = Number(e.target.value);
                                setReturnItems(prev => prev.map((row, i) => (i === idx ? { ...row, returnQty: value } : row)));
                              }}
                              className="input-clean"
                              style={{ width: '70px', padding: '4px 6px', textAlign: 'center', borderRadius: '6px' }}
                            />
                          </td>
                          <td style={{ fontFamily: 'monospace' }}>
                            {formatMoney(it.unitCost)}
                          </td>
                          <td>
                            <select 
                              className="select-clean"
                              value={it.reason}
                              onChange={e => {
                                const value = e.target.value;
                                setReturnItems(prev => prev.map((row, i) => (i === idx ? { ...row, reason: value } : row)));
                              }}
                              style={{ padding: '4px 8px', fontSize: '11px', borderRadius: '6px' }}
                            >
                              <option value="Damaged">{getTranslation(lang, 'purchaseReturns.reasonDamaged')}</option>
                              <option value="Expired">{getTranslation(lang, 'purchaseReturns.reasonExpired')}</option>
                              <option value="Defective">{getTranslation(lang, 'purchaseReturns.reasonDefective')}</option>
                              <option value="Excess">{getTranslation(lang, 'purchaseReturns.reasonExcess')}</option>
                              <option value="Other">{getTranslation(lang, 'purchaseReturns.reasonOther')}</option>
                            </select>
                          </td>
                          <td style={{ fontWeight: 700, fontFamily: 'monospace', color: '#ef4444' }}>
                            {formatMoney(it.returnQty * it.unitCost)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '12px' }}>
                  <div style={{ fontSize: '15px', fontWeight: 800, color: '#ef4444' }}>
                    {getTranslation(lang, 'purchaseReturns.totalAmount')}: {formatMoney(formTotalAmount)}
                  </div>
                </div>
              </div>

              <div>
                <label style={{ display: 'block', fontSize: '12px', fontWeight: 600, marginBottom: '4px' }}>
                  {getTranslation(lang, 'expenses.notes')}
                </label>
                <textarea 
                  rows={2}
                  value={notes}
                  onChange={e => setNotes(e.target.value)}
                  className="input-clean"
                  style={{ width: '100%', padding: '8px 12px', borderRadius: '8px', resize: 'none' }}
                />
              </div>

              {formError && (
                <p role="alert" className="m-0 flex items-center gap-1.5 text-xs font-semibold text-destructive">
                  <AlertCircle size={13} className="shrink-0" />
                  <span>{formError}</span>
                </p>
              )}

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px', marginTop: '10px' }}>
                <button 
                  type="button" 
                  className="btn-clean-secondary"
                  onClick={() => setIsCreateModalOpen(false)}
                >
                  {getTranslation(lang, 'purchaseReturns.cancel')}
                </button>
                <button 
                  type="submit" 
                  className="btn-clean-primary"
                  disabled={submitting || bills.length === 0}
                >
                  {getTranslation(lang, 'purchaseReturns.save')}
                </button>
              </div>
            </form>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Modal: View Details */}
      {selectedReturn && (
        <ModalBackdropPortal onClose={() => setSelectedReturn(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div 
            className="modal-content glass-panel" 
            style={{ maxWidth: '640px', width: '92%', borderRadius: '16px', padding: '24px' }} 
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                <div style={{ width: '36px', height: '36px', borderRadius: '10px', background: 'rgba(239, 68, 68, 0.1)', color: '#ef4444', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                  <RotateCcw size={20} />
                </div>
                <div>
                  <h3 style={{ margin: 0, fontSize: '17px', fontWeight: 700 }}>{selectedReturn.returnNumber}</h3>
                  <span className="text-xs text-muted-foreground" dir="auto">{selectedReturn.supplierName}</span>
                </div>
              </div>
              <button type="button" onClick={() => setSelectedReturn(null)} style={{ background: 'none', border: 'none', cursor: 'pointer', color: '#94a3b8' }}>
                <X size={18} />
              </button>
            </div>

            <div className="grid grid-cols-2 gap-2.5 bg-muted/50 border border-border/70 p-3 rounded-xl mb-4">
              <div>
                <span className="block text-[11px] text-muted-foreground">{getTranslation(lang, 'purchaseReturns.originalBill')}</span>
                <span className="text-xs font-semibold font-mono text-foreground" dir="ltr">{selectedReturn.originalBillNumber}</span>
              </div>
              <div>
                <span className="block text-[11px] text-muted-foreground">{getTranslation(lang, 'purchaseReturns.refundMethod')}</span>
                <span className="text-xs font-semibold text-foreground">
                  {selectedReturn.refundMethod === 'SUPPLIER_CREDIT'
                    ? getTranslation(lang, 'purchaseReturns.supplierCredit')
                    : getTranslation(lang, 'purchaseReturns.cashRefund')}
                </span>
              </div>
            </div>

            {/* Items */}
            <div className="max-h-52 overflow-y-auto mb-4 border border-border rounded-xl">
              <table className="table-clean text-xs">
                <thead>
                  <tr>
                    <th>{getTranslation(lang, 'purchaseReturns.product')}</th>
                    <th>{getTranslation(lang, 'purchaseReturns.returnQty')}</th>
                    <th>{getTranslation(lang, 'quotations.unitPrice')}</th>
                    <th>{getTranslation(lang, 'quotations.lineTotal')}</th>
                  </tr>
                </thead>
                <tbody>
                  {selectedReturn.items.map(it => (
                    <tr key={it.id}>
                      <td dir="auto">{it.productName} ({it.productSku})</td>
                      <td className="font-bold font-mono tabular-nums" dir="ltr">{it.returnQuantity}</td>
                      <td className="font-mono tabular-nums" dir="ltr">{formatMoney(it.unitCost)}</td>
                      <td className="font-bold font-mono tabular-nums text-destructive" dir="ltr">{formatMoney(it.lineTotal)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <div className="flex justify-end border-t border-border pt-3">
              <div className="text-base font-extrabold text-destructive tabular-nums" dir="ltr">
                {getTranslation(lang, 'purchaseReturns.totalAmount')}: {formatMoney(selectedReturn.totalAmount)}
              </div>
            </div>

            <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '16px' }}>
              <button 
                type="button" 
                className="btn-clean-secondary"
                onClick={() => setSelectedReturn(null)}
              >
                {getTranslation(lang, 'purchaseReturns.close')}
              </button>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Confirmation Dialog: Approve & Post Return */}
      {returnToApprove && (
        <ModalBackdropPortal onClose={() => setReturnToApprove(null)} dir={isAr ? 'rtl' : 'ltr'}>
          <div 
            className="modal-content glass-panel" 
            style={{ maxWidth: '440px', width: '92%', borderRadius: '16px', padding: '24px' }} 
            onClick={e => e.stopPropagation()}
            dir={isAr ? 'rtl' : 'ltr'}
          >
            <div style={{ display: 'flex', alignItems: 'center', gap: '10px', marginBottom: '14px' }}>
              <div style={{ width: '40px', height: '40px', borderRadius: '12px', background: 'rgba(34, 197, 94, 0.1)', color: '#16a34a', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                <CheckCircle2 size={24} />
              </div>
              <div>
                <h3 className="m-0 text-base font-bold text-foreground">{getTranslation(lang, 'purchaseReturns.confirmApprove')}</h3>
                <span className="text-xs font-mono text-muted-foreground" dir="ltr">{returnToApprove.returnNumber}</span>
              </div>
            </div>

            <p className="text-xs text-muted-foreground leading-relaxed m-0 mb-4">
              {getTranslation(lang, 'purchaseReturns.approveNotice')}
            </p>

            <div className="bg-destructive/10 border border-destructive/20 rounded-xl p-3 mb-4 space-y-1">
              <div className="flex justify-between text-xs">
                <span className="text-muted-foreground">{getTranslation(lang, 'purchaseReturns.supplier')}:</span>
                <span className="font-bold text-foreground" dir="auto">{returnToApprove.supplierName}</span>
              </div>
              <div className="flex justify-between text-xs">
                <span className="text-muted-foreground">{getTranslation(lang, 'purchaseReturns.totalAmount')}:</span>
                <span className="text-sm font-bold text-destructive font-mono tabular-nums" dir="ltr">
                  {formatMoney(returnToApprove.totalAmount)}
                </span>
              </div>
            </div>

            {approveError && (
              <p role="alert" className="m-0 mb-3 flex items-center gap-1.5 text-xs font-semibold text-destructive">
                <AlertCircle size={13} className="shrink-0" />
                <span>{approveError}</span>
              </p>
            )}

            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
              <button 
                type="button" 
                className="btn-clean-secondary"
                onClick={() => setReturnToApprove(null)}
              >
                {getTranslation(lang, 'purchaseReturns.cancel')}
              </button>
              <button 
                type="button" 
                className="btn-clean-primary"
                style={{ background: '#16a34a', borderColor: '#16a34a' }}
                onClick={() => { void handleConfirmApprove(); }}
                disabled={approving}
              >
                {getTranslation(lang, 'purchaseReturns.approve')}
              </button>
            </div>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
