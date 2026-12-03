import React, { useState, useEffect, useMemo, useRef, useCallback } from 'react';
import {
  FileSpreadsheet,
  Plus,
  Search,
  Trash2,
  Upload,
  Download,
  CheckCircle2,
  AlertTriangle,
  Warehouse as WarehouseIcon,
  Calendar,
  ShieldCheck,
  PackagePlus,
  ChevronDown,
  ChevronUp,
  Layers
} from 'lucide-react';
import { toast } from 'sonner';
import { Product, Warehouse } from '../../types/warehouse';
import { usePermissions } from '../../hooks/usePermissions';
import { useSettings } from '../../context/settings-context';
import { getTranslation } from '../../lib/i18n';
import { toLatinDigits } from '../../lib/formatters';
import {
  OpeningBalanceBatch,
  OpeningBalanceImportResponse,
  OpeningBalanceLineInput,
  OpeningBalanceSummaryResponse,
  WarehouseShelfOption,
  createManualOpeningBalance,
  downloadOpeningBalanceTemplate,
  fetchOpeningBalanceBatches,
  fetchWarehouseShelvesForOpeningBalance,
  translateOpeningBalanceError,
  uploadOpeningBalanceExcel
} from '../../services/openingBalanceService';

interface OpeningBalanceViewProps {
  lang: 'ar' | 'en';
  warehouses: Warehouse[];
  products: Product[];
  selectedWarehouseId?: string;
  onCommitted?: () => void;
}

interface DraftRow {
  rowKey: string;
  productId?: string | null;
  sku: string;
  barcode: string;
  name: string;
  unitOfMeasure: string;
  categoryName: string;
  isNewProduct: boolean;
  existingQty: number;
  existingCost: number;
  quantity: number;
  costPrice: number;
  sellingPrice: number;
  shelfId: string;
}

export default function OpeningBalanceView({
  lang,
  warehouses,
  products,
  selectedWarehouseId = 'ALL',
  onCommitted
}: OpeningBalanceViewProps) {
  const isAr = lang === 'ar';
  const t = useCallback((key: string) => getTranslation(lang, `openingBalance.${key}`), [lang]);
  const { formatMoney } = useSettings();
  const { canManageOpeningBalance } = usePermissions();

  const activeWarehouses = useMemo(
    () => warehouses.filter(w => !w.status || w.status === 'active'),
    [warehouses]
  );

  const [selectedWhInput, setSelectedWhInput] = useState<string>(() => {
    if (selectedWarehouseId && selectedWarehouseId !== 'ALL') {
      return selectedWarehouseId;
    }
    return activeWarehouses[0]?.id || '';
  });
  const warehouseId = selectedWhInput || activeWarehouses[0]?.id || '';

  const [effectiveDate, setEffectiveDate] = useState<string>(() => new Date().toISOString().slice(0, 10));
  const [notes, setNotes] = useState<string>('');
  const [activeTab, setActiveTab] = useState<'MANUAL' | 'EXCEL'>('MANUAL');
  const [shelvesState, setShelvesState] = useState<WarehouseShelfOption[]>([]);
  const shelves = useMemo(() => (warehouseId ? shelvesState : []), [warehouseId, shelvesState]);

  const [searchQuery, setSearchQuery] = useState<string>('');
  const [draftRows, setDraftRows] = useState<DraftRow[]>([]);
  const [isSubmittingManual, setIsSubmittingManual] = useState<boolean>(false);

  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [isValidatingExcel, setIsValidatingExcel] = useState<boolean>(false);
  const [isCommittingExcel, setIsCommittingExcel] = useState<boolean>(false);
  const [excelPreview, setExcelPreview] = useState<OpeningBalanceImportResponse | null>(null);
  const [excelError, setExcelError] = useState<string>('');
  const fileInputRef = useRef<HTMLInputElement>(null);

  const [summary, setSummary] = useState<OpeningBalanceSummaryResponse>({
    totalBatches: 0,
    totalUnits: 0,
    totalEquityValuation: 0,
    batches: []
  });
  const [isLoadingHistory, setIsLoadingHistory] = useState<boolean>(false);
  const [expandedBatchId, setExpandedBatchId] = useState<string | null>(null);

  const refreshHistory = useCallback(async () => {
    if (!canManageOpeningBalance) return;
    setIsLoadingHistory(true);
    try {
      const data = await fetchOpeningBalanceBatches(lang, warehouseId || undefined);
      setSummary(data);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : t('forbiddenNotice'));
    } finally {
      setIsLoadingHistory(false);
    }
  }, [canManageOpeningBalance, lang, warehouseId, t]);

  useEffect(() => {
    if (!canManageOpeningBalance) return;
    let cancelled = false;
    fetchOpeningBalanceBatches(lang, warehouseId || undefined)
      .then(data => {
        if (!cancelled) setSummary(data);
      })
      .catch(err => {
        if (!cancelled) toast.error(err instanceof Error ? err.message : t('forbiddenNotice'));
      });
    return () => {
      cancelled = true;
    };
  }, [canManageOpeningBalance, lang, warehouseId, t]);

  useEffect(() => {
    if (!warehouseId) return;
    let cancelled = false;
    fetchWarehouseShelvesForOpeningBalance(warehouseId).then(list => {
      if (!cancelled) setShelvesState(list);
    });
    return () => {
      cancelled = true;
    };
  }, [warehouseId]);

  const matchedCatalogProducts = useMemo(() => {
    const q = toLatinDigits(searchQuery).trim().toLowerCase();
    if (!q) return [];
    const addedIds = new Set(draftRows.map(r => r.productId).filter(Boolean));
    return products
      .filter(p => !addedIds.has(p.id))
      .filter(p =>
        p.nameAr.toLowerCase().includes(q) ||
        (p.nameEn || '').toLowerCase().includes(q) ||
        p.sku.toLowerCase().includes(q) ||
        (p.barcode || '').toLowerCase().includes(q)
      )
      .slice(0, 8);
  }, [searchQuery, products, draftRows]);

  const manualTotals = useMemo(() => {
    let totalUnits = 0;
    let totalValuation = 0;
    for (const row of draftRows) {
      const q = Math.max(0, Math.floor(Number(row.quantity) || 0));
      const c = Math.max(0, Number(row.costPrice) || 0);
      totalUnits += q;
      totalValuation += q * c;
    }
    return {
      linesCount: draftRows.length,
      totalUnits,
      totalValuation
    };
  }, [draftRows]);

  const handleAddExistingProduct = (product: Product) => {
    if (draftRows.some(r => r.productId === product.id)) return;
    setDraftRows(prev => [
      ...prev,
      {
        rowKey: `ex-${product.id}`,
        productId: product.id,
        sku: product.sku,
        barcode: product.barcode || '',
        name: isAr ? product.nameAr : (product.nameEn || product.nameAr),
        unitOfMeasure: product.unit || (isAr ? 'قطعة' : 'Piece'),
        categoryName: product.category || '',
        isNewProduct: false,
        existingQty: Number(product.currentStock) || 0,
        existingCost: Number(product.costPrice) || 0,
        quantity: 1,
        costPrice: Number(product.costPrice) || 0,
        sellingPrice: Number(product.sellingPrice) || 0,
        shelfId: ''
      }
    ]);
    setSearchQuery('');
  };

  const handleAddInlineNewProduct = () => {
    const seedName = searchQuery.trim();
    setDraftRows(prev => [
      ...prev,
      {
        rowKey: `new-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`,
        productId: null,
        sku: '',
        barcode: '',
        name: seedName,
        unitOfMeasure: isAr ? 'قطعة (Piece)' : 'Piece',
        categoryName: '',
        isNewProduct: true,
        existingQty: 0,
        existingCost: 0,
        quantity: 1,
        costPrice: 0,
        sellingPrice: 0,
        shelfId: ''
      }
    ]);
    setSearchQuery('');
  };

  const updateDraftRow = <K extends keyof DraftRow>(rowKey: string, field: K, value: DraftRow[K]) => {
    setDraftRows(prev => prev.map(row => (row.rowKey === rowKey ? { ...row, [field]: value } : row)));
  };

  const removeDraftRow = (rowKey: string) => {
    setDraftRows(prev => prev.filter(row => row.rowKey !== rowKey));
  };

  const handleSubmitManual = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!warehouseId) {
      toast.error(t('selectWarehouse'));
      return;
    }
    if (draftRows.length === 0) {
      toast.error(translateOpeningBalanceError(lang, 'ERR_OPENING_BALANCE_EMPTY'));
      return;
    }

    for (const row of draftRows) {
      if (row.isNewProduct && !row.name.trim()) {
        toast.error(translateOpeningBalanceError(lang, 'ERR_OPENING_BALANCE_NAME_REQUIRED'));
        return;
      }
      if (!Number.isInteger(Number(row.quantity)) || Number(row.quantity) <= 0) {
        toast.error(translateOpeningBalanceError(lang, 'ERR_INVALID_OPENING_QUANTITY'));
        return;
      }
      if (Number(row.costPrice) < 0) {
        toast.error(translateOpeningBalanceError(lang, 'ERR_INVALID_COST_PRICE'));
        return;
      }
    }

    const itemsPayload: OpeningBalanceLineInput[] = draftRows.map(row => ({
      productId: row.productId || null,
      sku: row.sku.trim() || undefined,
      barcode: row.barcode.trim() || undefined,
      name: row.name.trim(),
      unitOfMeasure: row.unitOfMeasure.trim() || undefined,
      categoryName: row.categoryName.trim() || undefined,
      quantity: Math.floor(Number(row.quantity)),
      costPrice: Number(row.costPrice) || 0,
      sellingPrice: Number(row.sellingPrice) || 0,
      shelfId: row.shelfId || null
    }));

    setIsSubmittingManual(true);
    try {
      const posted: OpeningBalanceBatch = await createManualOpeningBalance(lang, {
        warehouseId,
        effectiveDate: effectiveDate ? new Date(`${effectiveDate}T00:00:00Z`).toISOString() : undefined,
        notes: notes.trim() || undefined,
        items: itemsPayload
      });

      toast.success(t('successPostedToast').replace('{reference}', toLatinDigits(posted.referenceNumber)));
      setDraftRows([]);
      setNotes('');
      await refreshHistory();
      onCommitted?.();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : translateOpeningBalanceError(lang, 'ERR_OPENING_BALANCE_VALIDATION_FAILED'));
    } finally {
      setIsSubmittingManual(false);
    }
  };

  const handleSelectExcelFile = async (file: File | null) => {
    if (!file) return;
    if (!warehouseId) {
      toast.error(t('selectWarehouse'));
      return;
    }

    setSelectedFile(file);
    setExcelError('');
    setExcelPreview(null);
    setIsValidatingExcel(true);
    try {
      const preview = await uploadOpeningBalanceExcel(lang, {
        warehouseId,
        file,
        dryRun: true,
        effectiveDate: effectiveDate ? new Date(`${effectiveDate}T00:00:00Z`).toISOString() : undefined,
        notes: notes.trim() || undefined
      });
      setExcelPreview(preview);
    } catch (err) {
      setExcelError(err instanceof Error ? err.message : translateOpeningBalanceError(lang, 'ERR_IMPORT_INVALID_FORMAT'));
    } finally {
      setIsValidatingExcel(false);
    }
  };

  const handleCommitExcel = async () => {
    if (!selectedFile || !warehouseId || !excelPreview || excelPreview.invalidRows > 0 || excelPreview.validRows === 0) {
      return;
    }

    setIsCommittingExcel(true);
    setExcelError('');
    try {
      const result = await uploadOpeningBalanceExcel(lang, {
        warehouseId,
        file: selectedFile,
        dryRun: false,
        effectiveDate: effectiveDate ? new Date(`${effectiveDate}T00:00:00Z`).toISOString() : undefined,
        notes: notes.trim() || undefined
      });

      const refNo = result.batch?.referenceNumber || '';
      toast.success(t('successPostedToast').replace('{reference}', toLatinDigits(refNo)));
      setSelectedFile(null);
      setExcelPreview(null);
      setNotes('');
      if (fileInputRef.current) fileInputRef.current.value = '';
      await refreshHistory();
      onCommitted?.();
    } catch (err) {
      const msg = err instanceof Error ? err.message : translateOpeningBalanceError(lang, 'ERR_OPENING_BALANCE_VALIDATION_FAILED');
      setExcelError(msg);
      toast.error(msg);
    } finally {
      setIsCommittingExcel(false);
    }
  };

  const handleDownloadTemplate = async (format: 'xlsx' | 'csv') => {
    try {
      await downloadOpeningBalanceTemplate(lang, format);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : translateOpeningBalanceError(lang, 'ERR_IMPORT_INVALID_FORMAT'));
    }
  };

  if (!canManageOpeningBalance) {
    return (
      <div className="glass-panel" style={{ padding: '2rem', textAlign: 'center' }}>
        <ShieldCheck size={36} style={{ margin: '0 auto 0.75rem', color: 'var(--danger)' }} />
        <h3 style={{ margin: 0, color: 'var(--text-main)' }}>{t('forbiddenNotice')}</h3>
      </div>
    );
  }

  return (
    <div className="fade-in" style={{ display: 'flex', flexDirection: 'column', gap: '1.25rem' }}>
      {/* Header Banner */}
      <div
        className="glass-panel"
        style={{
          padding: '1.25rem 1.5rem',
          display: 'flex',
          flexWrap: 'wrap',
          justifyContent: 'space-between',
          alignItems: 'center',
          gap: '1rem',
          border: '1px solid var(--border-color)'
        }}
      >
        <div style={{ display: 'flex', alignItems: 'center', gap: '0.85rem' }}>
          <div
            style={{
              width: '44px',
              height: '44px',
              borderRadius: '12px',
              background: 'var(--primary-light)',
              color: 'var(--primary)',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center'
            }}
          >
            <Layers size={22} />
          </div>
          <div>
            <h2 style={{ margin: 0, fontSize: '1.2rem', fontWeight: 700, color: 'var(--text-main)' }}>
              {t('pageTitle')}
            </h2>
            <p style={{ margin: '0.25rem 0 0', fontSize: '0.85rem', color: 'var(--text-secondary)' }}>
              {t('pageSubtitle')}
            </p>
          </div>
        </div>

        <div
          style={{
            display: 'inline-flex',
            alignItems: 'center',
            gap: '0.5rem',
            padding: '0.45rem 0.85rem',
            borderRadius: '999px',
            background: 'var(--bg-elevated)',
            border: '1px solid var(--border-color)',
            fontSize: '0.8rem',
            fontWeight: 600,
            color: 'var(--text-main)'
          }}
        >
          <ShieldCheck size={15} style={{ color: 'var(--primary)' }} />
          <span>{t('equityBadge')}</span>
        </div>
      </div>

      {/* KPI Strip */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '1rem' }}>
        <div className="glass-panel" style={{ padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.8rem', color: 'var(--text-secondary)' }}>{t('kpiBatches')}</div>
          <div style={{ fontSize: '1.5rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '0.25rem', fontVariantNumeric: 'tabular-nums' }}>
            {toLatinDigits(summary.totalBatches)}
          </div>
        </div>
        <div className="glass-panel" style={{ padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.8rem', color: 'var(--text-secondary)' }}>{t('kpiUnits')}</div>
          <div style={{ fontSize: '1.5rem', fontWeight: 700, color: 'var(--text-main)', marginTop: '0.25rem', fontVariantNumeric: 'tabular-nums' }}>
            {toLatinDigits(summary.totalUnits.toLocaleString('en-US'))}
          </div>
        </div>
        <div className="glass-panel" style={{ padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.8rem', color: 'var(--text-secondary)' }}>{t('kpiValuation')}</div>
          <div style={{ fontSize: '1.5rem', fontWeight: 700, color: 'var(--primary)', marginTop: '0.25rem', fontVariantNumeric: 'tabular-nums' }}>
            {toLatinDigits(formatMoney(summary.totalEquityValuation))}
          </div>
        </div>
      </div>

      {/* Batch Context Controls + Entry Tabs */}
      <div className="glass-panel" style={{ padding: '1.25rem 1.5rem', display: 'flex', flexDirection: 'column', gap: '1rem' }}>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '0.85rem' }}>
          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', fontSize: '0.82rem', color: 'var(--text-secondary)' }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: '0.35rem', fontWeight: 600 }}>
              <WarehouseIcon size={14} /> {t('warehouseLabel')}
            </span>
            <select
              className="form-select"
              value={warehouseId}
              onChange={(e) => {
                setSelectedWhInput(e.target.value);
                setExcelPreview(null);
              }}
            >
              <option value="">{t('selectWarehouse')}</option>
              {activeWarehouses.map(wh => (
                <option key={wh.id} value={wh.id}>
                  {wh.nameAr || wh.nameEn}
                </option>
              ))}
            </select>
          </label>

          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', fontSize: '0.82rem', color: 'var(--text-secondary)' }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: '0.35rem', fontWeight: 600 }}>
              <Calendar size={14} /> {t('effectiveDateLabel')}
            </span>
            <input
              type="date"
              className="form-input"
              value={effectiveDate}
              onChange={(e) => setEffectiveDate(e.target.value)}
            />
          </label>

          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', fontSize: '0.82rem', color: 'var(--text-secondary)' }}>
            <span style={{ fontWeight: 600 }}>{t('notesLabel')}</span>
            <input
              type="text"
              className="form-input"
              placeholder={t('notesPlaceholder')}
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
            />
          </label>
        </div>

        {/* Tab Switcher */}
        <div style={{ display: 'flex', gap: '0.5rem', borderBottom: '1px solid var(--border-color)', paddingBottom: '0.75rem' }}>
          <button
            type="button"
            className={activeTab === 'MANUAL' ? 'btn-add-primary' : 'btn-secondary-flat'}
            onClick={() => setActiveTab('MANUAL')}
          >
            <Plus size={15} />
            <span>{t('tabManual')}</span>
          </button>
          <button
            type="button"
            className={activeTab === 'EXCEL' ? 'btn-add-primary' : 'btn-secondary-flat'}
            onClick={() => setActiveTab('EXCEL')}
          >
            <FileSpreadsheet size={15} />
            <span>{t('tabExcel')}</span>
          </button>
        </div>

        {activeTab === 'MANUAL' && (
          <form onSubmit={handleSubmitManual} style={{ display: 'flex', flexDirection: 'column', gap: '1rem' }}>
            {/* Search or Inline Add Product */}
            <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.75rem', alignItems: 'center' }}>
              <div style={{ position: 'relative', flex: '1 1 320px' }}>
                <Search
                  size={16}
                  style={{
                    position: 'absolute',
                    top: '50%',
                    transform: 'translateY(-50%)',
                    ...(isAr ? { right: '0.75rem' } : { left: '0.75rem' }),
                    color: 'var(--text-secondary)'
                  }}
                />
                <input
                  type="text"
                  className="form-input"
                  style={{ width: '100%', ...(isAr ? { paddingRight: '2.25rem' } : { paddingLeft: '2.25rem' }) }}
                  placeholder={t('searchProductPlaceholder')}
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                />
                {searchQuery.trim().length > 0 && (
                  <div
                    style={{
                      position: 'absolute',
                      top: '100%',
                      left: 0,
                      right: 0,
                      zIndex: 30,
                      marginTop: '0.25rem',
                      background: 'var(--bg-surface)',
                      border: '1px solid var(--border-color)',
                      borderRadius: '10px',
                      boxShadow: '0 10px 30px rgba(0,0,0,0.18)',
                      maxHeight: '260px',
                      overflowY: 'auto'
                    }}
                  >
                    {matchedCatalogProducts.length === 0 ? (
                      <div style={{ padding: '0.75rem 1rem', fontSize: '0.83rem', color: 'var(--text-secondary)' }}>
                        {t('noProductsMatched')}
                      </div>
                    ) : (
                      matchedCatalogProducts.map(prod => (
                        <button
                          key={prod.id}
                          type="button"
                          onClick={() => handleAddExistingProduct(prod)}
                          style={{
                            width: '100%',
                            padding: '0.6rem 0.9rem',
                            display: 'flex',
                            justifyContent: 'space-between',
                            alignItems: 'center',
                            background: 'transparent',
                            border: 'none',
                            borderBottom: '1px solid var(--border-color)',
                            cursor: 'pointer',
                            textAlign: isAr ? 'right' : 'left',
                            color: 'var(--text-main)'
                          }}
                        >
                          <div>
                            <div style={{ fontWeight: 600, fontSize: '0.88rem' }}>{isAr ? prod.nameAr : (prod.nameEn || prod.nameAr)}</div>
                            <div style={{ fontSize: '0.75rem', color: 'var(--text-secondary)', fontFamily: 'monospace' }}>
                              {toLatinDigits(prod.sku)} {prod.barcode ? `• ${toLatinDigits(prod.barcode)}` : ''}
                            </div>
                          </div>
                          <div style={{ fontSize: '0.78rem', color: 'var(--text-secondary)', fontVariantNumeric: 'tabular-nums' }}>
                            {t('prevQtyHint')}: {toLatinDigits(prod.currentStock)}
                          </div>
                        </button>
                      ))
                    )}
                  </div>
                )}
              </div>

              <button type="button" className="btn-secondary-flat" onClick={handleAddInlineNewProduct}>
                <PackagePlus size={15} />
                <span>{t('addInlineNewBtn')}</span>
              </button>
            </div>

            {/* Draft Lines Table */}
            <div className="table-responsive">
              <table className="custom-table" style={{ fontSize: '0.85rem' }}>
                <thead>
                  <tr>
                    <th>{t('colProduct')}</th>
                    <th>{t('colSku')}</th>
                    <th>{t('colQty')}</th>
                    <th>{t('colCostPrice')}</th>
                    <th>{t('colSellingPrice')}</th>
                    <th>{t('colShelf')}</th>
                    <th>{t('colLineTotal')}</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {draftRows.length === 0 ? (
                    <tr>
                      <td colSpan={8} style={{ textAlign: 'center', padding: '1.5rem', color: 'var(--text-secondary)' }}>
                        {t('searchProductPlaceholder')}
                      </td>
                    </tr>
                  ) : (
                    draftRows.map(row => {
                      const lineTotal = (Number(row.quantity) || 0) * (Number(row.costPrice) || 0);
                      return (
                        <tr key={row.rowKey}>
                          <td style={{ minWidth: '200px' }}>
                            {row.isNewProduct ? (
                              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.3rem' }}>
                                <span
                                  style={{
                                    display: 'inline-block',
                                    width: 'fit-content',
                                    padding: '0.1rem 0.45rem',
                                    borderRadius: '6px',
                                    fontSize: '0.7rem',
                                    fontWeight: 700,
                                    background: 'var(--primary-light)',
                                    color: 'var(--primary)'
                                  }}
                                >
                                  {t('badgeNewItem')}
                                </span>
                                <input
                                  type="text"
                                  className="form-input"
                                  placeholder={t('colProduct')}
                                  value={row.name}
                                  onChange={(e) => updateDraftRow(row.rowKey, 'name', e.target.value)}
                                />
                              </div>
                            ) : (
                              <div>
                                <div style={{ fontWeight: 600 }}>{row.name}</div>
                                <div style={{ fontSize: '0.75rem', color: 'var(--text-secondary)' }}>
                                  {t('badgeExistingItem')} • {t('prevQtyHint')}: {toLatinDigits(row.existingQty)}
                                </div>
                              </div>
                            )}
                          </td>
                          <td style={{ minWidth: '130px' }}>
                            {row.isNewProduct ? (
                              <input
                                type="text"
                                className="form-input"
                                placeholder="AUTO"
                                value={row.sku}
                                onChange={(e) => updateDraftRow(row.rowKey, 'sku', toLatinDigits(e.target.value))}
                              />
                            ) : (
                              <span style={{ fontFamily: 'monospace' }}>{toLatinDigits(row.sku)}</span>
                            )}
                          </td>
                          <td style={{ width: '105px' }}>
                            <input
                              type="number"
                              min={1}
                              step={1}
                              className="form-input"
                              style={{ fontVariantNumeric: 'tabular-nums' }}
                              value={row.quantity}
                              onChange={(e) => updateDraftRow(row.rowKey, 'quantity', Math.max(1, Math.floor(Number(e.target.value) || 0)))}
                            />
                          </td>
                          <td style={{ width: '135px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="form-input"
                              style={{ fontVariantNumeric: 'tabular-nums' }}
                              value={row.costPrice}
                              onChange={(e) => updateDraftRow(row.rowKey, 'costPrice', Math.max(0, Number(e.target.value) || 0))}
                            />
                          </td>
                          <td style={{ width: '135px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="form-input"
                              style={{ fontVariantNumeric: 'tabular-nums' }}
                              value={row.sellingPrice}
                              onChange={(e) => updateDraftRow(row.rowKey, 'sellingPrice', Math.max(0, Number(e.target.value) || 0))}
                            />
                          </td>
                          <td style={{ minWidth: '170px' }}>
                            <select
                              className="form-select"
                              value={row.shelfId}
                              onChange={(e) => updateDraftRow(row.rowKey, 'shelfId', e.target.value)}
                            >
                              <option value="">{t('unassignedShelfOption')}</option>
                              {shelves.map(s => (
                                <option key={s.id} value={s.id}>
                                  {toLatinDigits(s.code || s.name)} {s.code && s.name !== s.code ? `(${s.name})` : ''}
                                </option>
                              ))}
                            </select>
                          </td>
                          <td style={{ fontWeight: 700, fontVariantNumeric: 'tabular-nums', whiteSpace: 'nowrap' }}>
                            {toLatinDigits(formatMoney(lineTotal))}
                          </td>
                          <td>
                            <button
                              type="button"
                              className="btn-secondary-flat"
                              style={{ padding: '0.35rem 0.5rem', color: 'var(--danger)' }}
                              onClick={() => removeDraftRow(row.rowKey)}
                              aria-label="Remove row"
                            >
                              <Trash2 size={15} />
                            </button>
                          </td>
                        </tr>
                      );
                    })
                  )}
                </tbody>
              </table>
            </div>

            {/* Grand Valuation Summary & Submit */}
            <div
              style={{
                display: 'flex',
                flexWrap: 'wrap',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: '1rem',
                padding: '0.85rem 1rem',
                borderRadius: '10px',
                background: 'var(--bg-elevated)',
                border: '1px solid var(--border-color)'
              }}
            >
              <div style={{ display: 'flex', flexWrap: 'wrap', gap: '1.5rem', fontSize: '0.88rem', fontVariantNumeric: 'tabular-nums' }}>
                <span>
                  {t('summaryItemsCount')}: <strong>{toLatinDigits(manualTotals.linesCount)}</strong>
                </span>
                <span>
                  {t('summaryTotalUnits')}: <strong>{toLatinDigits(manualTotals.totalUnits)}</strong>
                </span>
                <span>
                  {t('summaryGrandTotal')}: <strong style={{ color: 'var(--primary)' }}>{toLatinDigits(formatMoney(manualTotals.totalValuation))}</strong>
                </span>
              </div>

              <button
                type="submit"
                className="btn-add-primary"
                disabled={isSubmittingManual || draftRows.length === 0 || !warehouseId}
              >
                <CheckCircle2 size={16} />
                <span>{isSubmittingManual ? t('submittingBtn') : t('submitManualBtn')}</span>
              </button>
            </div>
          </form>
        )}

        {activeTab === 'EXCEL' && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '1rem' }}>
            <div style={{ display: 'flex', flexWrap: 'wrap', justifyContent: 'space-between', alignItems: 'center', gap: '0.75rem' }}>
              <div style={{ fontSize: '0.82rem', color: 'var(--text-secondary)', maxWidth: '640px' }}>
                {t('excelGuide')}
              </div>
              <div style={{ display: 'flex', gap: '0.5rem' }}>
                <button type="button" className="btn-secondary-flat" onClick={() => handleDownloadTemplate('xlsx')}>
                  <Download size={15} />
                  <span>{t('downloadTemplateXlsx')}</span>
                </button>
                <button type="button" className="btn-secondary-flat" onClick={() => handleDownloadTemplate('csv')}>
                  <Download size={15} />
                  <span>{t('downloadTemplateCsv')}</span>
                </button>
              </div>
            </div>

            <div
              role="button"
              tabIndex={0}
              onClick={() => fileInputRef.current?.click()}
              onDragOver={(e) => e.preventDefault()}
              onDrop={(e) => {
                e.preventDefault();
                const file = e.dataTransfer.files?.[0] || null;
                handleSelectExcelFile(file);
              }}
              style={{
                border: '2px dashed var(--border-color)',
                borderRadius: '12px',
                padding: '1.75rem',
                textAlign: 'center',
                cursor: 'pointer',
                background: 'var(--bg-elevated)'
              }}
            >
              <Upload size={28} style={{ margin: '0 auto 0.5rem', color: 'var(--primary)' }} />
              <div style={{ fontWeight: 600, color: 'var(--text-main)' }}>{t('uploadDropTitle')}</div>
              <div style={{ fontSize: '0.8rem', color: 'var(--text-secondary)', marginTop: '0.25rem' }}>{t('uploadDropHint')}</div>
              {selectedFile && (
                <div style={{ marginTop: '0.6rem', fontSize: '0.85rem', fontWeight: 600, color: 'var(--primary)' }}>
                  {selectedFile.name}
                </div>
              )}
              <input
                ref={fileInputRef}
                type="file"
                accept=".xlsx,.csv"
                style={{ display: 'none' }}
                onChange={(e) => handleSelectExcelFile(e.target.files?.[0] || null)}
              />
            </div>

            {isValidatingExcel && (
              <div style={{ fontSize: '0.85rem', color: 'var(--text-secondary)' }}>{t('checkingPreview')}</div>
            )}

            {excelError && (
              <div
                style={{
                  padding: '0.75rem 1rem',
                  borderRadius: '8px',
                  border: '1px solid var(--danger)',
                  color: 'var(--danger)',
                  fontSize: '0.85rem',
                  display: 'flex',
                  alignItems: 'center',
                  gap: '0.5rem'
                }}
              >
                <AlertTriangle size={16} />
                <span>{excelError}</span>
              </div>
            )}

            {excelPreview && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: '1.25rem', fontSize: '0.85rem', fontVariantNumeric: 'tabular-nums' }}>
                  <span>
                    {getTranslation(lang, 'bulkImport.totalRows')}: <strong>{toLatinDigits(excelPreview.totalRows)}</strong>
                  </span>
                  <span style={{ color: 'var(--success, #16a34a)' }}>
                    {getTranslation(lang, 'bulkImport.validRows')}: <strong>{toLatinDigits(excelPreview.validRows)}</strong>
                  </span>
                  <span style={{ color: excelPreview.invalidRows > 0 ? 'var(--danger)' : 'var(--text-secondary)' }}>
                    {getTranslation(lang, 'bulkImport.invalidRows')}: <strong>{toLatinDigits(excelPreview.invalidRows)}</strong>
                  </span>
                  <span>
                    {t('summaryGrandTotal')}: <strong style={{ color: 'var(--primary)' }}>{toLatinDigits(formatMoney(excelPreview.totalValuation))}</strong>
                  </span>
                </div>

                <div className="table-responsive" style={{ maxHeight: '340px', overflowY: 'auto' }}>
                  <table className="custom-table" style={{ fontSize: '0.82rem' }}>
                    <thead>
                      <tr>
                        <th>#</th>
                        <th>{t('colSku')}</th>
                        <th>{t('colProduct')}</th>
                        <th>{t('colQty')}</th>
                        <th>{t('colCostPrice')}</th>
                        <th>{t('weightedCostCol')}</th>
                        <th>{t('colSellingPrice')}</th>
                        <th>{t('colShelf')}</th>
                        <th>{t('colLineTotal')}</th>
                        <th>{getTranslation(lang, 'bulkImport.colStatus')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {excelPreview.rows.map(r => (
                        <tr key={r.rowNumber}>
                          <td>{toLatinDigits(r.rowNumber)}</td>
                          <td style={{ fontFamily: 'monospace' }}>{toLatinDigits(r.sku)}</td>
                          <td>
                            <div style={{ fontWeight: 600 }}>{r.name || '—'}</div>
                            <div style={{ fontSize: '0.72rem', color: 'var(--text-secondary)' }}>
                              {r.isNewProduct ? t('badgeNewItem') : `${t('badgeExistingItem')} (${t('prevQtyHint')}: ${toLatinDigits(r.existingQuantity)})`}
                            </div>
                          </td>
                          <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(r.quantity)}</td>
                          <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(r.unitCost))}</td>
                          <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(r.resultingWeightedCost))}</td>
                          <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(r.sellingPrice))}</td>
                          <td>{r.shelfCode ? toLatinDigits(r.shelfCode) : t('unassignedShelfOption')}</td>
                          <td style={{ fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(r.lineTotal))}</td>
                          <td>
                            {r.isValid ? (
                              <span style={{ color: 'var(--success, #16a34a)', fontWeight: 600 }}>
                                {getTranslation(lang, 'bulkImport.statusValid')}
                              </span>
                            ) : (
                              <div style={{ color: 'var(--danger)', fontSize: '0.78rem' }}>
                                {r.errors.map(code => translateOpeningBalanceError(lang, code)).join(' • ')}
                              </div>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>

                <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
                  <button
                    type="button"
                    className="btn-add-primary"
                    disabled={isCommittingExcel || excelPreview.invalidRows > 0 || excelPreview.validRows === 0}
                    onClick={handleCommitExcel}
                  >
                    <CheckCircle2 size={16} />
                    <span>{isCommittingExcel ? t('submittingBtn') : t('confirmExcelBtn')}</span>
                  </button>
                </div>
              </div>
            )}
          </div>
        )}
      </div>

      {/* History Table */}
      <div className="glass-panel" style={{ padding: '1.25rem 1.5rem' }}>
        <h3 style={{ margin: '0 0 1rem', fontSize: '1rem', fontWeight: 700, color: 'var(--text-main)' }}>
          {t('historyTitle')}
        </h3>

        <div className="table-responsive">
          <table className="custom-table" style={{ fontSize: '0.84rem' }}>
            <thead>
              <tr>
                <th>{t('colRef')}</th>
                <th>{t('warehouseLabel')}</th>
                <th>{t('colDate')}</th>
                <th>{t('colMode')}</th>
                <th>{t('summaryItemsCount')}</th>
                <th>{t('summaryTotalUnits')}</th>
                <th>{t('summaryGrandTotal')}</th>
                <th>{t('colCreatedBy')}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {isLoadingHistory ? (
                <tr>
                  <td colSpan={9} style={{ textAlign: 'center', padding: '1.25rem', color: 'var(--text-secondary)' }}>
                    ...
                  </td>
                </tr>
              ) : summary.batches.length === 0 ? (
                <tr>
                  <td colSpan={9} style={{ textAlign: 'center', padding: '1.5rem', color: 'var(--text-secondary)' }}>
                    {t('historyEmpty')}
                  </td>
                </tr>
              ) : (
                summary.batches.map(batch => {
                  const isExpanded = expandedBatchId === batch.id;
                  return (
                    <React.Fragment key={batch.id}>
                      <tr>
                        <td style={{ fontFamily: 'monospace', fontWeight: 700 }}>{toLatinDigits(batch.referenceNumber)}</td>
                        <td>{batch.warehouseName}</td>
                        <td style={{ fontVariantNumeric: 'tabular-nums' }}>
                          {toLatinDigits(new Date(batch.effectiveDate).toISOString().slice(0, 10))}
                        </td>
                        <td>{batch.sourceMode === 'EXCEL_IMPORT' ? t('modeExcel') : t('modeManual')}</td>
                        <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(batch.totalItemsCount)}</td>
                        <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(batch.totalUnitsCount)}</td>
                        <td style={{ fontWeight: 700, color: 'var(--primary)', fontVariantNumeric: 'tabular-nums' }}>
                          {toLatinDigits(formatMoney(batch.totalValuation))}
                        </td>
                        <td>{batch.createdByName}</td>
                        <td>
                          <button
                            type="button"
                            className="btn-secondary-flat"
                            onClick={() => setExpandedBatchId(isExpanded ? null : batch.id)}
                          >
                            {isExpanded ? <ChevronUp size={14} /> : <ChevronDown size={14} />}
                            <span>{isExpanded ? t('hideDetails') : t('viewDetails')}</span>
                          </button>
                        </td>
                      </tr>
                      {isExpanded && (
                        <tr>
                          <td colSpan={9} style={{ background: 'var(--bg-elevated)', padding: '0.85rem' }}>
                            <table className="custom-table" style={{ fontSize: '0.8rem' }}>
                              <thead>
                                <tr>
                                  <th>{t('colSku')}</th>
                                  <th>{t('colProduct')}</th>
                                  <th>{t('colQty')}</th>
                                  <th>{t('colCostPrice')}</th>
                                  <th>{t('weightedCostCol')}</th>
                                  <th>{t('colSellingPrice')}</th>
                                  <th>{t('colShelf')}</th>
                                  <th>{t('colLineTotal')}</th>
                                </tr>
                              </thead>
                              <tbody>
                                {batch.items.map(it => (
                                  <tr key={it.id}>
                                    <td style={{ fontFamily: 'monospace' }}>{toLatinDigits(it.sku)}</td>
                                    <td>{it.productName}</td>
                                    <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(it.quantity)}</td>
                                    <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(it.unitCost))}</td>
                                    <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(it.resultingWeightedCost))}</td>
                                    <td style={{ fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(it.sellingPrice))}</td>
                                    <td>{it.shelfCode ? toLatinDigits(it.shelfCode) : t('unassignedShelfOption')}</td>
                                    <td style={{ fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>{toLatinDigits(formatMoney(it.lineTotal))}</td>
                                  </tr>
                                ))}
                              </tbody>
                            </table>
                          </td>
                        </tr>
                      )}
                    </React.Fragment>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}
