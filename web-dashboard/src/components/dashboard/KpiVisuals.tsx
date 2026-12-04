import { formatLatinPercent } from '@/lib/formatters';
import { cn } from '@/lib/utils';

interface MarginRingProps {
  /** Net profit divided by sales for the same period. `null` when there were no sales. */
  ratio: number | null;
  ariaLabel: string;
}

/**
 * Small ring showing the profit margin. The arc is drawn from the absolute ratio (capped at a full
 * circle for geometry only); the printed percentage is always the true value, including negatives.
 */
export function MarginRing({ ratio, ariaLabel }: MarginRingProps) {
  const size = 52;
  const stroke = 5;
  const radius = (size - stroke) / 2;
  const circumference = 2 * Math.PI * radius;
  const arc = ratio === null ? 0 : Math.min(Math.abs(ratio), 1) * circumference;
  const negative = ratio !== null && ratio < 0;

  return (
    <div className="relative h-[52px] w-[52px] shrink-0" role="img" aria-label={ariaLabel}>
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="-rotate-90">
        <circle cx={size / 2} cy={size / 2} r={radius} fill="none" strokeWidth={stroke} className="stroke-foreground/10" />
        {arc > 0 && (
          <circle
            cx={size / 2}
            cy={size / 2}
            r={radius}
            fill="none"
            strokeWidth={stroke}
            strokeLinecap="round"
            strokeDasharray={`${arc} ${circumference}`}
            className={cn(
              'transition-[stroke-dasharray] duration-500 ease-out-quint',
              negative ? 'stroke-rose-500' : 'stroke-emerald-500'
            )}
          />
        )}
      </svg>
      <span
        dir="ltr"
        className={cn(
          'absolute inset-0 flex items-center justify-center text-[10px] font-extrabold tabular-nums',
          negative ? 'text-rose-600 dark:text-rose-400' : 'text-foreground'
        )}
      >
        {ratio === null ? '—' : formatLatinPercent(ratio * 100, 0)}
      </span>
    </div>
  );
}

interface SplitBarProps {
  cash: number;
  bank: number;
  cashLabel: string;
  bankLabel: string;
}

/** Proportion of the treasury held as cash vs. in banks. Empty track when both are zero. */
export function SplitBar({ cash, bank, cashLabel, bankLabel }: SplitBarProps) {
  const total = cash + bank;
  const cashShare = total > 0 ? (cash / total) * 100 : 0;
  const bankShare = total > 0 ? (bank / total) * 100 : 0;

  return (
    <div className="space-y-1.5">
      <div className="flex h-1.5 w-full gap-0.5 overflow-hidden rounded-full bg-foreground/[0.08]" aria-hidden>
        <span className="h-full rounded-full bg-primary transition-[width] duration-500 ease-out-quint" style={{ width: `${cashShare}%` }} />
        <span className="h-full rounded-full bg-indigo-300 transition-[width] duration-500 ease-out-quint dark:bg-indigo-400" style={{ width: `${bankShare}%` }} />
      </div>
      <div className="flex items-center justify-between gap-2 text-[11px] font-medium text-muted-foreground">
        <span className="inline-flex items-center gap-1.5">
          <span className="h-1.5 w-1.5 rounded-full bg-primary" aria-hidden />
          {cashLabel}
        </span>
        <span className="inline-flex items-center gap-1.5">
          <span className="h-1.5 w-1.5 rounded-full bg-indigo-300 dark:bg-indigo-400" aria-hidden />
          {bankLabel}
        </span>
      </div>
    </div>
  );
}
