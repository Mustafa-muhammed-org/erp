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
  Layers,
  Columns3
} from '@/components/shared/icons';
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
  OpeningBalancePreviewRow,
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

const SYSTEM_MAPPABLE_FIELDS = [
  'name',
  'quantity',
  'costprice',
  'sellingprice',
  'sku',
  'barcode',
  'category',
  'unit',
  'shelfcode',
  'minstocklevel'
] as const;

const cardStyle: React.CSSProperties = {
  background: 'var(--card)',
  border: '1px solid var(--border)',
  borderRadius: '14px',
  boxShadow: 'var(--shadow-card)'
};

const fieldControlStyle: React.CSSProperties = {
  width: '100%',
  background: 'var(--card)',
  border: '1px solid var(--input)',
  borderRadius: '8px',
  padding: '0.52rem 0.75rem',
  fontSize: '0.86rem',
  color: 'var(--foreground)',
  outline: 'none'
};

const tableHeaderCellStyle: React.CSSProperties = {
  padding: '12px 14px',
  fontSize: '0.78rem',
  fontWeight: 700,
  color: 'var(--muted-foreground)',
  whiteSpace: 'nowrap',
  borderBottom: '1px solid var(--border)'
};

const tableBodyCellStyle: React.CSSProperties = {
  padding: '11px 14px',
  borderBottom: '1px solid var(--border)',
  color: 'var(--foreground)',
  verticalAlign: 'middle'
};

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
  const [isDropzoneActive, setIsDropzoneActive] = useState<boolean>(false);
  const [isValidatingExcel, setIsValidatingExcel] = useState<boolean>(false);
  const [isCommittingExcel, setIsCommittingExcel] = useState<boolean>(false);
  const [columnOverrides, setColumnOverrides] = useState<Record<number, string>>({});
  const [excelPreview, setExcelPreview] = useState<OpeningBalanceImportResponse | null>(null);
  const [editablePreviewRows, setEditablePreviewRows] = useState<OpeningBalancePreviewRow[]>([]);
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
      .filter(p => !p.isBundle && !addedIds.has(p.id))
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

  const excelLiveTotals = useMemo(() => {
    let validRows = 0;
    let invalidRows = 0;
    let totalUnits = 0;
    let totalValuation = 0;

    for (const row of editablePreviewRows) {
      if (row.isValid && row.quantity > 0 && row.unitCost >= 0) {
        validRows++;
        totalUnits += row.quantity;
        totalValuation += row.quantity * row.unitCost;
      } else {
        invalidRows++;
      }
    }
    return { validRows, invalidRows, totalUnits, totalValuation };
  }, [editablePreviewRows]);

  const handleAddExistingProduct = (product: Product) => {
    if (draftRows.some(r => r.productId === product.id)) return;
    const whStock = Array.isArray(product.warehouseStocks)
      ? product.warehouseStocks.find(ws => String(ws.warehouseId).toLowerCase() === warehouseId.toLowerCase())
      : null;

    setDraftRows(prev => [
      ...prev,
      {
        rowKey: `ex-${product.id}`,
        productId: product.id,
        sku: product.sku,
        barcode: product.barcode || '',
        name: isAr ? product.nameAr : (product.nameEn || product.nameAr),
        unitOfMeasure: product.unit || (isAr ? 'قطعة' : 'Piece'),
        categoryName: product.category || (isAr ? 'عام' : 'General'),
        isNewProduct: false,
        existingQty: whStock ? Number(whStock.quantity) || 0 : 0,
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
        unitOfMeasure: isAr ? 'قطعة' : 'Piece',
        categoryName: isAr ? 'عام' : 'General',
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
        sourceMode: 'MANUAL',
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

  const runExcelDryRunPreview = async (file: File, mappingOverrides?: Record<number, string>) => {
    if (!warehouseId) {
      toast.error(t('selectWarehouse'));
      return;
    }

    setExcelError('');
    setIsValidatingExcel(true);
    try {
      const preview = await uploadOpeningBalanceExcel(lang, {
        warehouseId,
        file,
        dryRun: true,
        effectiveDate: effectiveDate ? new Date(`${effectiveDate}T00:00:00Z`).toISOString() : undefined,
        notes: notes.trim() || undefined,
        columnMapping: mappingOverrides
      });
      setExcelPreview(preview);
      setEditablePreviewRows(preview.rows);

      if (preview.detectedColumns && !mappingOverrides) {
        const nextOverrides: Record<number, string> = {};
        for (const col of preview.detectedColumns) {
          nextOverrides[col.columnIndex] = col.mappedField || 'ignore';
        }
        setColumnOverrides(nextOverrides);
      }
    } catch (err) {
      setExcelPreview(null);
      setEditablePreviewRows([]);
      setExcelError(err instanceof Error ? err.message : translateOpeningBalanceError(lang, 'ERR_IMPORT_INVALID_FORMAT'));
    } finally {
      setIsValidatingExcel(false);
    }
  };

  const handleSelectExcelFile = async (file: File | null) => {
    if (!file) return;
    setSelectedFile(file);
    setColumnOverrides({});
    await runExcelDryRunPreview(file);
  };

  const handleColumnMappingChange = async (colIndex: number, nextField: string) => {
    if (!selectedFile) return;
    const updated = { ...columnOverrides };
    if (nextField !== 'ignore') {
      for (const [k, v] of Object.entries(updated)) {
        if (Number(k) !== colIndex && v === nextField) {
          updated[Number(k)] = 'ignore';
        }
      }
    }
    updated[colIndex] = nextField;
    setColumnOverrides(updated);
    await runExcelDryRunPreview(selectedFile, updated);
  };

  const updatePreviewRowNumber = (
    rowNumber: number,
    field: 'unitCost' | 'sellingPrice' | 'quantity',
    rawVal: number
  ) => {
    const cleanVal = field === 'quantity' ? Math.max(1, Math.floor(rawVal || 0)) : Math.max(0, rawVal || 0);
    setEditablePreviewRows(prev =>
      prev.map(row => {
        if (row.rowNumber !== rowNumber) return row;
        const nextCost = field === 'unitCost' ? cleanVal : row.unitCost;
        const nextSale = field === 'sellingPrice' ? cleanVal : row.sellingPrice;
        const nextQty = field === 'quantity' ? cleanVal : row.quantity;
        const weighted = row.existingQuantity > 0
          ? Number((((row.existingQuantity * row.previousUnitCost) + (nextQty * nextCost)) / (row.existingQuantity + nextQty)).toFixed(4))
          : nextCost;
        return {
          ...row,
          quantity: nextQty,
          unitCost: nextCost,
          sellingPrice: nextSale,
          resultingWeightedCost: weighted,
          lineTotal: Number((nextQty * nextCost).toFixed(4))
        };
      })
    );
  };

  const handleCommitExcel = async () => {
    if (!warehouseId || editablePreviewRows.length === 0 || excelLiveTotals.invalidRows > 0 || excelLiveTotals.validRows === 0) {
      return;
    }

    setIsCommittingExcel(true);
    setExcelError('');
    try {
      const itemsPayload: OpeningBalanceLineInput[] = editablePreviewRows.map(row => ({
        productId: row.existingProductId || null,
        sku: row.sku === '(AUTO)' ? undefined : row.sku,
        barcode: row.barcode || undefined,
        name: row.name,
        unitOfMeasure: row.unitOfMeasure || undefined,
        categoryName: row.categoryName || undefined,
        quantity: Math.floor(row.quantity),
        costPrice: Number(row.unitCost) || 0,
        sellingPrice: Number(row.sellingPrice) || 0,
        shelfId: row.shelfId || null,
        shelfCode: row.shelfCode || undefined
      }));

      const committedBatch = await createManualOpeningBalance(lang, {
        warehouseId,
        effectiveDate: effectiveDate ? new Date(`${effectiveDate}T00:00:00Z`).toISOString() : undefined,
        notes: notes.trim() || undefined,
        sourceMode: 'EXCEL_IMPORT',
        items: itemsPayload
      });

      toast.success(t('successPostedToast').replace('{reference}', toLatinDigits(committedBatch.referenceNumber)));
      setSelectedFile(null);
      setExcelPreview(null);
      setEditablePreviewRows([]);
      setColumnOverrides({});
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
      <div style={{ ...cardStyle, padding: '2rem', textAlign: 'center' }}>
        <ShieldCheck size={36} style={{ margin: '0 auto 0.75rem', color: 'var(--destructive)' }} />
        <h3 style={{ margin: 0, color: 'var(--foreground)' }}>{t('forbiddenNotice')}</h3>
      </div>
    );
  }

  return (
    <div className="fade-in" dir={isAr ? 'rtl' : 'ltr'} style={{ display: 'flex', flexDirection: 'column', gap: '1.25rem' }}>
      {/* Header Banner */}
      <div
        style={{
          ...cardStyle,
          padding: '1.25rem 1.5rem',
          display: 'flex',
          flexWrap: 'wrap',
          justifyContent: 'space-between',
          alignItems: 'center',
          gap: '1rem'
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
              justifyContent: 'center',
              flexShrink: 0
            }}
          >
            <Layers size={22} />
          </div>
          <div>
            <h2 style={{ margin: 0, fontSize: '1.2rem', fontWeight: 700, color: 'var(--foreground)' }}>
              {t('pageTitle')}
            </h2>
            <p style={{ margin: '0.25rem 0 0', fontSize: '0.84rem', color: 'var(--muted-foreground)' }}>
              {t('pageSubtitle')}
            </p>
          </div>
        </div>

        <div
          style={{
            display: 'inline-flex',
            alignItems: 'center',
            gap: '0.5rem',
            padding: '0.45rem 0.9rem',
            borderRadius: '999px',
            background: 'var(--primary-light)',
            border: '1px solid var(--primary-border)',
            fontSize: '0.8rem',
            fontWeight: 700,
            color: 'var(--primary)'
          }}
        >
          <ShieldCheck size={15} />
          <span>{t('equityBadge')}</span>
        </div>
      </div>

      {/* KPI Cards */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '1rem' }}>
        <div style={{ ...cardStyle, padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.82rem', fontWeight: 600, color: 'var(--muted-foreground)' }}>{t('kpiBatches')}</div>
          <div
            className="tabular-nums"
            style={{ fontSize: '1.55rem', fontWeight: 800, color: 'var(--foreground)', marginTop: '0.35rem' }}
          >
            {toLatinDigits(summary.totalBatches.toLocaleString('en-US'))}
          </div>
        </div>
        <div style={{ ...cardStyle, padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.82rem', fontWeight: 600, color: 'var(--muted-foreground)' }}>{t('kpiUnits')}</div>
          <div
            className="tabular-nums"
            style={{ fontSize: '1.55rem', fontWeight: 800, color: 'var(--foreground)', marginTop: '0.35rem' }}
          >
            {toLatinDigits(summary.totalUnits.toLocaleString('en-US'))}
          </div>
        </div>
        <div style={{ ...cardStyle, padding: '1rem 1.25rem' }}>
          <div style={{ fontSize: '0.82rem', fontWeight: 600, color: 'var(--muted-foreground)' }}>{t('kpiValuation')}</div>
          <div
            className="tabular-nums"
            style={{ fontSize: '1.55rem', fontWeight: 800, color: 'var(--primary)', marginTop: '0.35rem' }}
          >
            <bdi dir="ltr">{formatMoney(summary.totalEquityValuation)}</bdi>
          </div>
        </div>
      </div>

      {/* Entry Form Card */}
      <div style={{ ...cardStyle, padding: '1.25rem 1.5rem', display: 'flex', flexDirection: 'column', gap: '1.15rem' }}>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '0.95rem' }}>
          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--muted-foreground)' }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: '0.35rem', fontWeight: 700, color: 'var(--foreground)' }}>
              <WarehouseIcon size={14} style={{ color: 'var(--primary)' }} /> {t('warehouseLabel')}
            </span>
            <select
              style={fieldControlStyle}
              value={warehouseId}
              onChange={(e) => {
                setSelectedWhInput(e.target.value);
                setExcelPreview(null);
                setEditablePreviewRows([]);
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

          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--muted-foreground)' }}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: '0.35rem', fontWeight: 700, color: 'var(--foreground)' }}>
              <Calendar size={14} style={{ color: 'var(--primary)' }} /> {t('effectiveDateLabel')}
            </span>
            <input
              type="date"
              style={fieldControlStyle}
              value={effectiveDate}
              onChange={(e) => setEffectiveDate(e.target.value)}
            />
          </label>

          <label style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem', fontSize: '0.82rem', color: 'var(--muted-foreground)' }}>
            <span style={{ fontWeight: 700, color: 'var(--foreground)' }}>{t('notesLabel')}</span>
            <input
              type="text"
              style={fieldControlStyle}
              placeholder={t('notesPlaceholder')}
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
            />
          </label>
        </div>

        {/* Tab Switcher */}
        <div style={{ display: 'flex', gap: '0.6rem', borderBottom: '1px solid var(--border)', paddingBottom: '0.85rem' }}>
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
                    color: 'var(--muted-foreground)'
                  }}
                />
                <input
                  type="text"
                  style={{
                    ...fieldControlStyle,
                    ...(isAr ? { paddingRight: '2.3rem' } : { paddingLeft: '2.3rem' })
                  }}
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
                      marginTop: '0.35rem',
                      background: 'var(--popover)',
                      border: '1px solid var(--border)',
                      borderRadius: '10px',
                      boxShadow: 'var(--shadow-elevated)',
                      maxHeight: '260px',
                      overflowY: 'auto'
                    }}
                  >
                    {matchedCatalogProducts.length === 0 ? (
                      <div style={{ padding: '0.8rem 1rem', fontSize: '0.83rem', color: 'var(--muted-foreground)' }}>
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
                            padding: '0.65rem 0.95rem',
                            display: 'flex',
                            justifyContent: 'space-between',
                            alignItems: 'center',
                            background: 'transparent',
                            border: 'none',
                            borderBottom: '1px solid var(--border)',
                            cursor: 'pointer',
                            textAlign: isAr ? 'right' : 'left',
                            color: 'var(--foreground)'
                          }}
                        >
                          <div>
                            <div style={{ fontWeight: 700, fontSize: '0.88rem' }}>{isAr ? prod.nameAr : (prod.nameEn || prod.nameAr)}</div>
                            <div style={{ fontSize: '0.76rem', color: 'var(--muted-foreground)', fontFamily: 'monospace' }}>
                              {toLatinDigits(prod.sku)} {prod.barcode ? `• ${toLatinDigits(prod.barcode)}` : ''}
                            </div>
                          </div>
                          <div className="tabular-nums" style={{ fontSize: '0.78rem', color: 'var(--muted-foreground)' }}>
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

            {/* Structured Manual Entry Table */}
            <div style={{ border: '1px solid var(--border)', borderRadius: '12px', overflowX: 'auto', background: 'var(--card)' }}>
              <table style={{ width: '100%', minWidth: '820px', borderCollapse: 'collapse', textAlign: isAr ? 'right' : 'left', fontSize: '0.85rem' }}>
                <thead>
                  <tr style={{ background: 'var(--muted)' }}>
                    <th style={tableHeaderCellStyle}>{t('colProduct')}</th>
                    <th style={tableHeaderCellStyle}>{t('colSku')}</th>
                    <th style={tableHeaderCellStyle}>{t('colQty')}</th>
                    <th style={tableHeaderCellStyle}>{t('colCostPrice')}</th>
                    <th style={tableHeaderCellStyle}>{t('colSellingPrice')}</th>
                    <th style={tableHeaderCellStyle}>{t('colShelf')}</th>
                    <th style={tableHeaderCellStyle}>{t('colLineTotal')}</th>
                    <th style={tableHeaderCellStyle} />
                  </tr>
                </thead>
                <tbody>
                  {draftRows.length === 0 ? (
                    <tr>
                      <td colSpan={8} style={{ textAlign: 'center', padding: '2rem 1rem', color: 'var(--muted-foreground)' }}>
                        {t('searchProductPlaceholder')}
                      </td>
                    </tr>
                  ) : (
                    draftRows.map(row => {
                      const lineTotal = (Number(row.quantity) || 0) * (Number(row.costPrice) || 0);
                      return (
                        <tr key={row.rowKey}>
                          <td style={{ ...tableBodyCellStyle, minWidth: '210px' }}>
                            {row.isNewProduct ? (
                              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
                                <span
                                  style={{
                                    display: 'inline-block',
                                    width: 'fit-content',
                                    padding: '2px 8px',
                                    borderRadius: '6px',
                                    fontSize: '0.72rem',
                                    fontWeight: 700,
                                    background: 'var(--primary-light)',
                                    color: 'var(--primary)'
                                  }}
                                >
                                  {t('badgeNewItem')}
                                </span>
                                <input
                                  type="text"
                                  style={fieldControlStyle}
                                  placeholder={t('colProduct')}
                                  value={row.name}
                                  onChange={(e) => updateDraftRow(row.rowKey, 'name', e.target.value)}
                                />
                              </div>
                            ) : (
                              <div>
                                <div style={{ fontWeight: 700 }}>{row.name}</div>
                                <div style={{ fontSize: '0.75rem', color: 'var(--muted-foreground)' }}>
                                  {t('badgeExistingItem')} • {t('prevQtyHint')}: {toLatinDigits(row.existingQty)}
                                </div>
                              </div>
                            )}
                          </td>
                          <td style={{ ...tableBodyCellStyle, minWidth: '130px' }}>
                            {row.isNewProduct ? (
                              <input
                                type="text"
                                style={fieldControlStyle}
                                placeholder="AUTO"
                                value={row.sku}
                                onChange={(e) => updateDraftRow(row.rowKey, 'sku', toLatinDigits(e.target.value))}
                              />
                            ) : (
                              <span style={{ fontFamily: 'monospace' }}>{toLatinDigits(row.sku)}</span>
                            )}
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '110px' }}>
                            <input
                              type="number"
                              min={1}
                              step={1}
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={row.quantity}
                              onChange={(e) => updateDraftRow(row.rowKey, 'quantity', Math.max(1, Math.floor(Number(e.target.value) || 0)))}
                            />
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '140px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={row.costPrice}
                              onChange={(e) => updateDraftRow(row.rowKey, 'costPrice', Math.max(0, Number(e.target.value) || 0))}
                            />
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '140px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={row.sellingPrice}
                              onChange={(e) => updateDraftRow(row.rowKey, 'sellingPrice', Math.max(0, Number(e.target.value) || 0))}
                            />
                          </td>
                          <td style={{ ...tableBodyCellStyle, minWidth: '180px' }}>
                            <select
                              style={fieldControlStyle}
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
                          <td className="tabular-nums" style={{ ...tableBodyCellStyle, fontWeight: 700, whiteSpace: 'nowrap' }}>
                            <bdi dir="ltr">{formatMoney(lineTotal)}</bdi>
                          </td>
                          <td style={tableBodyCellStyle}>
                            <button
                              type="button"
                              className="btn-secondary-flat"
                              style={{ padding: '0.35rem 0.5rem', color: 'var(--destructive)' }}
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
                padding: '0.95rem 1.15rem',
                borderRadius: '10px',
                background: 'var(--muted)',
                border: '1px solid var(--border)'
              }}
            >
              <div className="tabular-nums" style={{ display: 'flex', flexWrap: 'wrap', gap: '1.5rem', fontSize: '0.88rem' }}>
                <span>
                  {t('summaryItemsCount')}: <strong>{toLatinDigits(manualTotals.linesCount)}</strong>
                </span>
                <span>
                  {t('summaryTotalUnits')}: <strong>{toLatinDigits(manualTotals.totalUnits.toLocaleString('en-US'))}</strong>
                </span>
                <span>
                  {t('summaryGrandTotal')}:{' '}
                  <strong style={{ color: 'var(--primary)' }}>
                    <bdi dir="ltr">{formatMoney(manualTotals.totalValuation)}</bdi>
                  </strong>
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
            {/* Clean RTL-safe guidance + template download bar */}
            <div
              style={{
                display: 'flex',
                flexWrap: 'wrap',
                justifyContent: 'space-between',
                alignItems: 'flex-start',
                gap: '0.85rem',
                padding: '0.9rem 1rem',
                borderRadius: '10px',
                background: 'var(--muted)',
                border: '1px solid var(--border)'
              }}
            >
              <div style={{ flex: '1 1 420px', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div style={{ fontSize: '0.85rem', fontWeight: 700, color: 'var(--foreground)' }}>{t('excelGuide')}</div>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem' }}>
                  {SYSTEM_MAPPABLE_FIELDS.slice(0, 9).map(fieldKey => (
                    <span
                      key={fieldKey}
                      style={{
                        padding: '2px 9px',
                        borderRadius: '999px',
                        fontSize: '0.75rem',
                        fontWeight: 600,
                        background: 'var(--card)',
                        border: '1px solid var(--border)',
                        color: 'var(--foreground)'
                      }}
                    >
                      {t(`field_${fieldKey}`)}
                    </span>
                  ))}
                </div>
                <div style={{ fontSize: '0.78rem', color: 'var(--muted-foreground)' }}>{t('excelShelfNote')}</div>
              </div>

              <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap' }}>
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

            {/* Clearly Bordered Dropzone */}
            <div
              role="button"
              tabIndex={0}
              onClick={() => fileInputRef.current?.click()}
              onDragOver={(e) => {
                e.preventDefault();
                setIsDropzoneActive(true);
              }}
              onDragLeave={() => setIsDropzoneActive(false)}
              onDrop={(e) => {
                e.preventDefault();
                setIsDropzoneActive(false);
                const file = e.dataTransfer.files?.[0] || null;
                handleSelectExcelFile(file);
              }}
              style={{
                border: `2px dashed ${isDropzoneActive ? 'var(--primary)' : 'var(--border)'}`,
                borderRadius: '14px',
                padding: '2.25rem 1.5rem',
                textAlign: 'center',
                cursor: 'pointer',
                background: isDropzoneActive ? 'var(--primary-light)' : 'var(--muted)',
                transition: 'all 0.15s ease'
              }}
            >
              <Upload size={32} style={{ margin: '0 auto 0.6rem', color: 'var(--primary)' }} />
              <div style={{ fontWeight: 700, fontSize: '0.95rem', color: 'var(--foreground)' }}>{t('uploadDropTitle')}</div>
              <div style={{ fontSize: '0.82rem', color: 'var(--muted-foreground)', marginTop: '0.3rem' }}>{t('uploadDropHint')}</div>
              {selectedFile && (
                <div
                  style={{
                    marginTop: '0.75rem',
                    display: 'inline-block',
                    padding: '4px 12px',
                    borderRadius: '999px',
                    background: 'var(--card)',
                    border: '1px solid var(--primary-border)',
                    fontSize: '0.84rem',
                    fontWeight: 700,
                    color: 'var(--primary)'
                  }}
                >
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
              <div style={{ fontSize: '0.85rem', color: 'var(--muted-foreground)' }}>{t('checkingPreview')}</div>
            )}

            {excelError && (
              <div
                style={{
                  padding: '0.85rem 1rem',
                  borderRadius: '10px',
                  border: '1px solid var(--badge-red-border)',
                  background: 'var(--badge-red-bg)',
                  color: 'var(--badge-red-fg)',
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

            {/* Smart Rule-Based Column Mapping Bar */}
            {excelPreview?.detectedColumns && excelPreview.detectedColumns.length > 0 && (
              <div
                style={{
                  padding: '1rem 1.15rem',
                  borderRadius: '12px',
                  border: '1px solid var(--border)',
                  background: 'var(--card)',
                  display: 'flex',
                  flexDirection: 'column',
                  gap: '0.75rem'
                }}
              >
                <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem', fontWeight: 700, fontSize: '0.9rem', color: 'var(--foreground)' }}>
                  <Columns3 size={16} style={{ color: 'var(--primary)' }} />
                  <span>{t('columnMappingTitle')}</span>
                </div>
                <div style={{ fontSize: '0.8rem', color: 'var(--muted-foreground)' }}>{t('columnMappingHint')}</div>

                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '0.75rem' }}>
                  {excelPreview.detectedColumns.map(col => {
                    const currentMapped = columnOverrides[col.columnIndex] ?? col.mappedField ?? 'ignore';
                    const isUnmapped = currentMapped === 'ignore';
                    return (
                      <div
                        key={col.columnIndex}
                        style={{
                          padding: '0.65rem 0.75rem',
                          borderRadius: '10px',
                          border: `1px solid ${isUnmapped ? 'var(--badge-amber-border)' : 'var(--border)'}`,
                          background: isUnmapped ? 'var(--badge-amber-bg)' : 'var(--muted)',
                          display: 'flex',
                          flexDirection: 'column',
                          gap: '0.4rem'
                        }}
                      >
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '0.4rem' }}>
                          <span style={{ fontSize: '0.8rem', fontWeight: 700, color: 'var(--foreground)' }} dir="auto">
                            {col.headerName}
                          </span>
                          <span
                            style={{
                              fontSize: '0.7rem',
                              fontWeight: 700,
                              padding: '1px 6px',
                              borderRadius: '6px',
                              background: isUnmapped ? 'var(--card)' : 'var(--badge-emerald-bg)',
                              color: isUnmapped ? 'var(--badge-amber-fg)' : 'var(--badge-emerald-fg)'
                            }}
                          >
                            {isUnmapped ? t('needsMappingBadge') : t('autoMatchedBadge')}
                          </span>
                        </div>
                        <select
                          style={fieldControlStyle}
                          value={currentMapped}
                          onChange={(e) => handleColumnMappingChange(col.columnIndex, e.target.value)}
                        >
                          <option value="ignore">{t('ignoreColumnOption')}</option>
                          {SYSTEM_MAPPABLE_FIELDS.map(f => (
                            <option key={f} value={f}>
                              {t(`field_${f}`)}
                            </option>
                          ))}
                        </select>
                      </div>
                    );
                  })}
                </div>
              </div>
            )}

            {/* Preview & Inline Editable Table */}
            {excelPreview && (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.9rem' }}>
                <div className="tabular-nums" style={{ display: 'flex', flexWrap: 'wrap', gap: '1.25rem', fontSize: '0.86rem' }}>
                  <span>
                    {getTranslation(lang, 'bulkImport.totalRows')}: <strong>{toLatinDigits(editablePreviewRows.length)}</strong>
                  </span>
                  <span style={{ color: 'var(--badge-emerald-fg)' }}>
                    {getTranslation(lang, 'bulkImport.validRows')}: <strong>{toLatinDigits(excelLiveTotals.validRows)}</strong>
                  </span>
                  <span style={{ color: excelLiveTotals.invalidRows > 0 ? 'var(--destructive)' : 'var(--muted-foreground)' }}>
                    {getTranslation(lang, 'bulkImport.invalidRows')}: <strong>{toLatinDigits(excelLiveTotals.invalidRows)}</strong>
                  </span>
                  <span>
                    {t('summaryGrandTotal')}:{' '}
                    <strong style={{ color: 'var(--primary)' }}>
                      <bdi dir="ltr">{formatMoney(excelLiveTotals.totalValuation)}</bdi>
                    </strong>
                  </span>
                </div>

                <div style={{ border: '1px solid var(--border)', borderRadius: '12px', overflow: 'auto', maxHeight: '380px', background: 'var(--card)' }}>
                  <table style={{ width: '100%', minWidth: '900px', borderCollapse: 'collapse', textAlign: isAr ? 'right' : 'left', fontSize: '0.82rem' }}>
                    <thead>
                      <tr style={{ background: 'var(--muted)' }}>
                        <th style={tableHeaderCellStyle}>#</th>
                        <th style={tableHeaderCellStyle}>{t('colSku')}</th>
                        <th style={tableHeaderCellStyle}>{t('colProduct')}</th>
                        <th style={tableHeaderCellStyle}>{t('colQty')}</th>
                        <th style={tableHeaderCellStyle}>{t('colCostPrice')}</th>
                        <th style={tableHeaderCellStyle}>{t('weightedCostCol')}</th>
                        <th style={tableHeaderCellStyle}>{t('colSellingPrice')}</th>
                        <th style={tableHeaderCellStyle}>{t('colShelf')}</th>
                        <th style={tableHeaderCellStyle}>{t('colLineTotal')}</th>
                        <th style={tableHeaderCellStyle}>{getTranslation(lang, 'bulkImport.colStatus')}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {editablePreviewRows.map(r => (
                        <tr key={r.rowNumber}>
                          <td className="tabular-nums" style={tableBodyCellStyle}>{toLatinDigits(r.rowNumber)}</td>
                          <td style={{ ...tableBodyCellStyle, fontFamily: 'monospace' }}>{toLatinDigits(r.sku)}</td>
                          <td style={tableBodyCellStyle}>
                            <div style={{ fontWeight: 700 }}>{r.name || '—'}</div>
                            <div style={{ fontSize: '0.73rem', color: 'var(--muted-foreground)' }}>
                              {r.isNewProduct ? t('badgeNewItem') : `${t('badgeExistingItem')} (${t('prevQtyHint')}: ${toLatinDigits(r.existingQuantity)})`}
                            </div>
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '96px' }}>
                            <input
                              type="number"
                              min={1}
                              step={1}
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={r.quantity}
                              onChange={(e) => updatePreviewRowNumber(r.rowNumber, 'quantity', Number(e.target.value))}
                            />
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '125px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={r.unitCost}
                              onChange={(e) => updatePreviewRowNumber(r.rowNumber, 'unitCost', Number(e.target.value))}
                            />
                          </td>
                          <td className="tabular-nums" style={tableBodyCellStyle}>
                            <bdi dir="ltr">{formatMoney(r.resultingWeightedCost)}</bdi>
                          </td>
                          <td style={{ ...tableBodyCellStyle, width: '125px' }}>
                            <input
                              type="number"
                              min={0}
                              step="any"
                              className="tabular-nums"
                              style={fieldControlStyle}
                              value={r.sellingPrice}
                              onChange={(e) => updatePreviewRowNumber(r.rowNumber, 'sellingPrice', Number(e.target.value))}
                            />
                          </td>
                          <td style={tableBodyCellStyle}>{r.shelfCode ? toLatinDigits(r.shelfCode) : t('unassignedShelfOption')}</td>
                          <td className="tabular-nums" style={{ ...tableBodyCellStyle, fontWeight: 700, whiteSpace: 'nowrap' }}>
                            <bdi dir="ltr">{formatMoney(r.lineTotal)}</bdi>
                          </td>
                          <td style={tableBodyCellStyle}>
                            {r.isValid ? (
                              <span style={{ color: 'var(--badge-emerald-fg)', fontWeight: 700 }}>
                                {getTranslation(lang, 'bulkImport.statusValid')}
                              </span>
                            ) : (
                              <div style={{ color: 'var(--destructive)', fontSize: '0.78rem', fontWeight: 600 }}>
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
                    disabled={isCommittingExcel || excelLiveTotals.invalidRows > 0 || excelLiveTotals.validRows === 0}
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

      {/* History Card */}
      <div style={{ ...cardStyle, padding: '1.25rem 1.5rem' }}>
        <h3 style={{ margin: '0 0 1rem', fontSize: '1.02rem', fontWeight: 700, color: 'var(--foreground)' }}>
          {t('historyTitle')}
        </h3>

        <div style={{ border: '1px solid var(--border)', borderRadius: '12px', overflowX: 'auto', background: 'var(--card)' }}>
          <table style={{ width: '100%', minWidth: '820px', borderCollapse: 'collapse', textAlign: isAr ? 'right' : 'left', fontSize: '0.84rem' }}>
            <thead>
              <tr style={{ background: 'var(--muted)' }}>
                <th style={tableHeaderCellStyle}>{t('colRef')}</th>
                <th style={tableHeaderCellStyle}>{t('warehouseLabel')}</th>
                <th style={tableHeaderCellStyle}>{t('colDate')}</th>
                <th style={tableHeaderCellStyle}>{t('colMode')}</th>
                <th style={tableHeaderCellStyle}>{t('summaryItemsCount')}</th>
                <th style={tableHeaderCellStyle}>{t('summaryTotalUnits')}</th>
                <th style={tableHeaderCellStyle}>{t('summaryGrandTotal')}</th>
                <th style={tableHeaderCellStyle}>{t('colCreatedBy')}</th>
                <th style={tableHeaderCellStyle} />
              </tr>
            </thead>
            <tbody>
              {isLoadingHistory ? (
                <tr>
                  <td colSpan={9} style={{ textAlign: 'center', padding: '1.5rem', color: 'var(--muted-foreground)' }}>
                    ...
                  </td>
                </tr>
              ) : summary.batches.length === 0 ? (
                <tr>
                  <td colSpan={9} style={{ textAlign: 'center', padding: '2rem 1rem', color: 'var(--muted-foreground)' }}>
                    {t('historyEmpty')}
                  </td>
                </tr>
              ) : (
                summary.batches.map(batch => {
                  const isExpanded = expandedBatchId === batch.id;
                  return (
                    <React.Fragment key={batch.id}>
                      <tr>
                        <td style={{ ...tableBodyCellStyle, fontFamily: 'monospace', fontWeight: 700 }}>{toLatinDigits(batch.referenceNumber)}</td>
                        <td style={tableBodyCellStyle}>{batch.warehouseName}</td>
                        <td className="tabular-nums" style={tableBodyCellStyle}>
                          {toLatinDigits(new Date(batch.effectiveDate).toISOString().slice(0, 10))}
                        </td>
                        <td style={tableBodyCellStyle}>{batch.sourceMode === 'EXCEL_IMPORT' ? t('modeExcel') : t('modeManual')}</td>
                        <td className="tabular-nums" style={tableBodyCellStyle}>{toLatinDigits(batch.totalItemsCount)}</td>
                        <td className="tabular-nums" style={tableBodyCellStyle}>{toLatinDigits(batch.totalUnitsCount.toLocaleString('en-US'))}</td>
                        <td className="tabular-nums" style={{ ...tableBodyCellStyle, fontWeight: 700, color: 'var(--primary)', whiteSpace: 'nowrap' }}>
                          <bdi dir="ltr">{formatMoney(batch.totalValuation)}</bdi>
                        </td>
                        <td style={tableBodyCellStyle}>{batch.createdByName}</td>
                        <td style={tableBodyCellStyle}>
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
                          <td colSpan={9} style={{ background: 'var(--muted)', padding: '1rem' }}>
                            <div style={{ border: '1px solid var(--border)', borderRadius: '10px', overflowX: 'auto', background: 'var(--card)' }}>
                              <table style={{ width: '100%', borderCollapse: 'collapse', textAlign: isAr ? 'right' : 'left', fontSize: '0.8rem' }}>
                                <thead>
                                  <tr style={{ background: 'var(--muted)' }}>
                                    <th style={tableHeaderCellStyle}>{t('colSku')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colProduct')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colQty')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colCostPrice')}</th>
                                    <th style={tableHeaderCellStyle}>{t('weightedCostCol')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colSellingPrice')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colShelf')}</th>
                                    <th style={tableHeaderCellStyle}>{t('colLineTotal')}</th>
                                  </tr>
                                </thead>
                                <tbody>
                                  {batch.items.map(it => (
                                    <tr key={it.id}>
                                      <td style={{ ...tableBodyCellStyle, fontFamily: 'monospace' }}>{toLatinDigits(it.sku)}</td>
                                      <td style={tableBodyCellStyle}>{it.productName}</td>
                                      <td className="tabular-nums" style={tableBodyCellStyle}>{toLatinDigits(it.quantity)}</td>
                                      <td className="tabular-nums" style={tableBodyCellStyle}><bdi dir="ltr">{formatMoney(it.unitCost)}</bdi></td>
                                      <td className="tabular-nums" style={tableBodyCellStyle}><bdi dir="ltr">{formatMoney(it.resultingWeightedCost)}</bdi></td>
                                      <td className="tabular-nums" style={tableBodyCellStyle}><bdi dir="ltr">{formatMoney(it.sellingPrice)}</bdi></td>
                                      <td style={tableBodyCellStyle}>{it.shelfCode ? toLatinDigits(it.shelfCode) : t('unassignedShelfOption')}</td>
                                      <td className="tabular-nums" style={{ ...tableBodyCellStyle, fontWeight: 700 }}><bdi dir="ltr">{formatMoney(it.lineTotal)}</bdi></td>
                                    </tr>
                                  ))}
                                </tbody>
                              </table>
                            </div>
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
