import React from 'react';
import { Plus, Store, ArrowDownToLine, Wallet, ArrowLeftRight, Scan } from '@/components/shared/icons';
import type { IconComponent } from '@/components/shared/icons';
import { getTranslation } from '../lib/i18n';
import { cn } from '@/lib/utils';

export interface QuickOperationsBarProps {
  onNewProduct?: () => void;
  onPos?: () => void;
  onInboundReceipt?: () => void;
  onQuickExpense?: () => void;
  onSerialLookup?: () => void;
  onTransfer?: () => void;
  isAr?: boolean;
  lang?: 'ar' | 'en';
  className?: string;
}

interface Tile {
  id: string;
  labelKey: string;
  icon: IconComponent;
  onClick?: () => void;
  featured?: boolean;
}

export const QuickOperationsBar: React.FC<QuickOperationsBarProps> = ({
  onNewProduct,
  onPos,
  onInboundReceipt,
  onQuickExpense,
  onSerialLookup,
  onTransfer,
  isAr = true,
  lang,
  className
}) => {
  const effectiveLang = lang || (isAr ? 'ar' : 'en');
  const t = (key: string) => getTranslation(effectiveLang, key);

  const tiles: Tile[] = [
    { id: 'pos', labelKey: 'ui.quickOps.posTerminal', icon: Store, onClick: onPos, featured: true },
    { id: 'inbound', labelKey: 'ui.quickOps.inboundGoods', icon: ArrowDownToLine, onClick: onInboundReceipt },
    { id: 'newItem', labelKey: 'ui.quickOps.newItem', icon: Plus, onClick: onNewProduct },
    { id: 'expense', labelKey: 'ui.quickOps.newExpense', icon: Wallet, onClick: onQuickExpense },
    { id: 'transfer', labelKey: 'ui.quickOps.interTransfer', icon: ArrowLeftRight, onClick: onTransfer },
    { id: 'serial', labelKey: 'ui.quickOps.serialLookup', icon: Scan, onClick: onSerialLookup },
  ];
  const visibleTiles = tiles.filter((tile) => Boolean(tile.onClick));

  return (
    <section aria-label={t('ui.quickOps.title')} className={cn('grid grid-cols-2 gap-2.5 sm:grid-cols-3 xl:grid-cols-6', className)}>
      {visibleTiles.map(({ id, labelKey, icon: Icon, onClick, featured }) => (
        <button
          key={id}
          type="button"
          onClick={onClick}
          className={cn(
            'flex h-[52px] min-w-0 cursor-pointer items-center gap-2.5 rounded-2xl border px-3.5 text-start text-xs font-bold shadow-2xs',
            'transition-[transform,background-color,border-color] duration-200 ease-out-quint active:scale-[0.98]',
            'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
            featured
              ? 'border-transparent bg-primary text-primary-foreground hover:bg-primary/90'
              : 'border-border bg-muted/60 text-foreground hover:border-primary/25 hover:bg-primary/[0.07] dark:bg-muted/50 dark:hover:bg-primary/20'
          )}
        >
          <Icon size={17} className={cn('shrink-0', featured ? 'text-primary-foreground' : 'text-primary dark:text-indigo-300')} />
          <span className="truncate">{t(labelKey)}</span>
        </button>
      ))}
    </section>
  );
};

export default QuickOperationsBar;
