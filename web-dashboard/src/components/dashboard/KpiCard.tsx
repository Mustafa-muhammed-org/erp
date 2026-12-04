import type { KeyboardEvent, ReactNode } from 'react';
import type { IconComponent } from '@/components/shared/icons';
import { cn } from '@/lib/utils';

export type KpiTone = 'primary' | 'emerald' | 'amber' | 'sky' | 'rose';

const TONE_ICON: Record<KpiTone, string> = {
  primary: 'text-primary dark:text-indigo-300',
  emerald: 'text-emerald-600 dark:text-emerald-400',
  amber: 'text-amber-600 dark:text-amber-400',
  sky: 'text-sky-600 dark:text-sky-400',
  rose: 'text-rose-600 dark:text-rose-400',
};

/** `lead` is the one Electric Indigo tile of a screen (the home's period sales). */
export type KpiVariant = 'default' | 'lead';

interface KpiCardProps {
  icon: IconComponent;
  tone?: KpiTone;
  label: string;
  /** The main figure. Rendered left-to-right so digits and currency codes keep their order. */
  value: ReactNode;
  /** Unit word shown after the figure in reading order (e.g. "items"). Kept outside the LTR figure so Arabic reads correctly. */
  unit?: string;
  /** Marks the tile as an active filter. */
  selected?: boolean;
  /** Small pill next to the label (period, status). */
  badge?: ReactNode;
  /** Extra header control, e.g. the show/hide valuation toggle. Its clicks must stop propagation. */
  headerAction?: ReactNode;
  /** A small visual built from the same real figures (ring, split bar). Sits at the inline end of the value. */
  visual?: ReactNode;
  /** Supporting line or status chip at the bottom of the tile. */
  footer?: ReactNode;
  valueClassName?: string;
  className?: string;
  variant?: KpiVariant;
  onClick?: () => void;
}

export default function KpiCard({
  icon: Icon,
  tone = 'primary',
  label,
  value,
  unit,
  selected = false,
  badge,
  headerAction,
  visual,
  footer,
  valueClassName,
  className,
  variant = 'default',
  onClick,
}: KpiCardProps) {
  const interactive = Boolean(onClick);
  const lead = variant === 'lead';

  const handleKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (!onClick || event.target !== event.currentTarget) return;
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      onClick();
    }
  };

  return (
    <div
      role={interactive ? 'button' : undefined}
      tabIndex={interactive ? 0 : undefined}
      aria-label={interactive ? label : undefined}
      aria-pressed={interactive && selected ? true : undefined}
      onClick={onClick}
      onKeyDown={interactive ? handleKeyDown : undefined}
      className={cn(
        'flex min-w-0 flex-col gap-3 rounded-2xl p-[18px]',
        lead ? 'border border-transparent bg-gradient-to-br from-primary to-indigo-800 text-white' : 'border border-border shadow-2xs bg-muted/60 dark:bg-muted/50',
        interactive &&
          'cursor-pointer transition-[background-color,box-shadow] duration-200 ease-out-quint focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
        interactive && !lead && 'hover:border-primary/25 hover:bg-muted dark:hover:bg-muted/80',
        interactive && lead && 'hover:shadow-hover',
        selected && 'border-primary/40 bg-primary/[0.06] ring-2 ring-inset ring-primary/20 dark:border-primary/60 dark:bg-primary/15',
        className
      )}
    >
      <div className="flex items-center justify-between gap-2">
        <div className="flex min-w-0 items-center gap-2">
          <Icon size={15} className={cn('shrink-0', lead ? 'text-white/75' : TONE_ICON[tone])} />
          <span className={cn('truncate text-xs font-semibold', lead ? 'text-white/80' : 'text-muted-foreground')}>{label}</span>
        </div>
        {(badge || headerAction) && (
          <div className="flex shrink-0 items-center gap-1.5">
            {badge}
            {headerAction}
          </div>
        )}
      </div>

      <div className="flex items-center justify-between gap-3">
        <div className="flex min-w-0 flex-wrap items-baseline gap-x-1.5 gap-y-1">
          <span
            dir="ltr"
            className={cn(
              'inline-block max-w-full break-words text-2xl font-black leading-none tracking-[-0.03em] tabular-nums',
              lead ? 'text-white sm:text-[1.75rem]' : 'text-foreground',
              valueClassName
            )}
          >
            {value}
          </span>
          {unit && <span className={cn('text-xs font-semibold', lead ? 'text-white/75' : 'text-muted-foreground')}>{unit}</span>}
        </div>
        {visual}
      </div>

      {footer && (
        <div className={cn('mt-auto min-w-0 text-[11px] font-medium', lead ? 'text-white/85' : 'text-muted-foreground')}>{footer}</div>
      )}
    </div>
  );
}
