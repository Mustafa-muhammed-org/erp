import React, { useEffect } from 'react';
import { createPortal } from 'react-dom';
import { RefreshCw, X } from '@/components/shared/icons';
import { getTranslation } from '../../lib/i18n';
import { RackBayItem, ShelfFormError, ShelfFormValues, ShelfStatus } from './shelfTypes';

interface ShelfFormModalProps {
  isOpen: boolean;
  lang: 'ar' | 'en';
  editingShelf: RackBayItem | null;
  values: ShelfFormValues;
  error: ShelfFormError | null;
  isSaving: boolean;
  onChange: (patch: Partial<ShelfFormValues>) => void;
  onClose: () => void;
  onSubmit: (e: React.FormEvent) => void;
}

export const ShelfFormModal: React.FC<ShelfFormModalProps> = ({
  isOpen,
  lang,
  editingShelf,
  values,
  error,
  isSaving,
  onChange,
  onClose,
  onSubmit
}) => {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseRacks.${key}`);

  useEffect(() => {
    if (!isOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isOpen, onClose]);

  if (!isOpen || typeof document === 'undefined') return null;

  const zonePresets = [
    tr('zonePresetShowroom'),
    tr('zonePresetMain'),
    tr('zonePresetWorkshop')
  ];

  const statusOptions: { value: ShelfStatus; label: string }[] = [
    { value: 'Available', label: tr('statusAvailable') },
    { value: 'Full', label: tr('statusFull') }
  ];

  return createPortal(
    <div
      className="fixed inset-0 z-[10000] bg-black/60 backdrop-blur-xs flex items-center justify-center p-4"
      dir={lang === 'ar' ? 'rtl' : 'ltr'}
      onClick={onClose}
    >
      <div
        role="dialog"
        aria-modal="true"
        className="w-full max-w-md rounded-2xl bg-card border border-border shadow-2xl p-5"
        onClick={e => e.stopPropagation()}
      >
        <div className="flex items-center justify-between gap-2 mb-4">
          <h3 className="text-base font-extrabold text-foreground m-0">
            {editingShelf ? tr('shelfModalEditTitle') : tr('shelfModalAddTitle')}
          </h3>
          <button
            type="button"
            onClick={onClose}
            aria-label={tr('cancelBtn')}
            className="p-1.5 rounded-lg bg-muted border border-border text-muted-foreground hover:text-foreground transition-colors"
          >
            <X size={16} />
          </button>
        </div>

        <form onSubmit={onSubmit} className="space-y-3.5">
          {error && (
            <div className="p-2.5 rounded-xl bg-rose-500/10 border border-rose-500/20 text-xs font-semibold text-rose-600 dark:text-rose-400 flex flex-wrap items-center justify-between gap-2">
              <span>{error.message}</span>
              {error.meta && (
                <span dir="ltr" className="text-[10px] opacity-85 bg-rose-500/10 px-1.5 py-0.5 rounded">
                  {error.meta}
                </span>
              )}
            </div>
          )}

          <div>
            <label className="block text-xs font-bold text-foreground mb-1">{tr('shelfNameLabel')}</label>
            <input
              type="text"
              required
              autoFocus
              value={values.name}
              onChange={e => onChange({ name: e.target.value })}
              placeholder={tr('shelfNamePlaceholder')}
              className="w-full h-10 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
            />
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label className="block text-xs font-bold text-foreground mb-1">{tr('shelfCodeLabel')}</label>
              <input
                type="text"
                dir="ltr"
                value={values.code}
                onChange={e => onChange({ code: e.target.value })}
                placeholder={tr('shelfCodePlaceholder')}
                className="w-full h-10 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs tracking-wide focus:outline-none focus:ring-2 focus:ring-ring"
              />
            </div>

            <div>
              <label className="block text-xs font-bold text-foreground mb-1">{tr('shelfStatusLabel')}</label>
              <div className="grid grid-cols-2 gap-1 p-1 rounded-xl bg-muted border border-border h-10">
                {statusOptions.map(opt => {
                  const active = values.status === opt.value;
                  return (
                    <button
                      key={opt.value}
                      type="button"
                      onClick={() => onChange({ status: opt.value })}
                      className={`rounded-lg text-xs font-bold transition-colors ${
                        active
                          ? 'bg-card text-primary shadow-xs border border-border/60'
                          : 'text-muted-foreground hover:text-foreground'
                      }`}
                    >
                      {opt.label}
                    </button>
                  );
                })}
              </div>
            </div>
          </div>

          <div>
            <label className="block text-xs font-bold text-foreground mb-1">{tr('shelfZoneLabel')}</label>
            <input
              type="text"
              value={values.zone}
              onChange={e => onChange({ zone: e.target.value })}
              placeholder={tr('shelfZonePlaceholder')}
              className="w-full h-10 px-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring"
            />
            <div className="flex flex-wrap items-center gap-1.5 mt-1.5">
              {zonePresets.map(preset => (
                <button
                  key={preset}
                  type="button"
                  onClick={() => onChange({ zone: preset })}
                  className={`px-2 py-0.5 rounded-full text-[11px] font-semibold border transition-colors ${
                    values.zone.trim() === preset
                      ? 'bg-primary/10 border-primary/30 text-primary'
                      : 'bg-muted/70 border-border text-muted-foreground hover:text-foreground'
                  }`}
                >
                  {preset}
                </button>
              ))}
            </div>
          </div>

          <div>
            <label className="block text-xs font-bold text-foreground mb-1">{tr('shelfNotesLabel')}</label>
            <textarea
              rows={2}
              value={values.notes}
              onChange={e => onChange({ notes: e.target.value })}
              placeholder={tr('shelfNotesPlaceholder')}
              className="w-full p-3 rounded-xl border border-input bg-muted/60 text-foreground text-xs focus:outline-none focus:ring-2 focus:ring-ring resize-none"
            />
          </div>

          <div className="flex items-center justify-end gap-2 pt-2">
            <button
              type="button"
              onClick={onClose}
              className="px-4 h-9 rounded-xl border border-border bg-muted text-foreground text-xs font-bold hover:bg-muted/80 transition-colors"
            >
              {tr('cancelBtn')}
            </button>
            <button
              type="submit"
              disabled={isSaving}
              className="btn-add-primary px-4 h-9 rounded-xl text-xs font-bold inline-flex items-center gap-1.5 disabled:opacity-60"
            >
              {isSaving && <RefreshCw size={13} className="animate-spin" />}
              <span>{isSaving ? tr('savingBtn') : tr('saveShelfBtn')}</span>
            </button>
          </div>
        </form>
      </div>
    </div>,
    document.body
  );
};
