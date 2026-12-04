import { useState } from 'react';
import { LayoutGroup, motion } from 'motion/react';
import { Moon, Sun, Warehouse as WarehouseIcon } from '@/components/shared/icons';
import { Input } from '@/components/ui/input';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select';
import { getTranslation } from '@/lib/i18n';
import { formatLatinDate } from '@/lib/formatters';
import { cn } from '@/lib/utils';

const glideSpring = { type: 'spring', stiffness: 520, damping: 42, mass: 0.9 } as const;

export interface DashboardPeriodOption {
  id: string;
  key: string;
}

export interface DashboardWarehouseOption {
  id: string;
  label: string;
}

interface DashboardScopeBarProps {
  lang: 'ar' | 'en';
  userName: string;
  periodOptions: DashboardPeriodOption[];
  selectedPeriodId: string;
  onPeriodChange: (id: string) => void;
  customDateFrom: string;
  customDateTo: string;
  onCustomDateFromChange: (value: string) => void;
  onCustomDateToChange: (value: string) => void;
  warehouseOptions: DashboardWarehouseOption[];
  selectedWarehouseId: string;
  onWarehouseChange: (id: string) => void;
  className?: string;
}

function greetingKey(hour: number): string {
  if (hour >= 5 && hour < 12) return 'ui.dashboard.greetingMorning';
  if (hour >= 12 && hour < 17) return 'ui.dashboard.greetingAfternoon';
  return 'ui.dashboard.greetingEvening';
}

/**
 * Top of the home screen: the greeting, then the period and warehouse that scope every figure below.
 * Inbex toolbar language: a neutral segmented control with a white pill that glides to the selection.
 */
export default function DashboardScopeBar({
  lang,
  userName,
  periodOptions,
  selectedPeriodId,
  onPeriodChange,
  customDateFrom,
  customDateTo,
  onCustomDateFromChange,
  onCustomDateToChange,
  warehouseOptions,
  selectedWarehouseId,
  onWarehouseChange,
  className,
}: DashboardScopeBarProps) {
  const t = (key: string) => getTranslation(lang, key);
  // Captured once per mount: the greeting and date describe when the user opened the view.
  const [openedAt] = useState(() => new Date());
  const hour = openedAt.getHours();
  const GreetingIcon = hour >= 5 && hour < 17 ? Sun : Moon;

  return (
    <section className={cn('flex flex-col gap-4', className)}>
      <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-4">
        <div className="min-w-0">
          <p className="m-0 inline-flex items-center gap-1.5 text-xs font-medium text-muted-foreground">
            <GreetingIcon size={14} className="text-primary dark:text-indigo-300" />
            <span>{t(greetingKey(hour))}</span>
            <span className="text-muted-foreground/70">{formatLatinDate(openedAt, lang, { weekday: 'long', day: 'numeric', month: 'long' })}</span>
          </p>
          <h2 className="m-0 mt-1 truncate text-lg font-extrabold tracking-[-0.02em] text-foreground">
            <bdi>{userName}</bdi>
          </h2>
        </div>

        <div className="flex min-w-0 max-w-full flex-wrap items-center gap-2">
          <LayoutGroup id="dashboard-period">
            <div
              role="radiogroup"
              aria-label={t('ui.dashboard.periodLabel')}
              className="flex max-w-full items-center gap-0.5 overflow-x-auto rounded-xl bg-muted p-1 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden"
            >
              {periodOptions.map((opt) => {
                const isActive = selectedPeriodId === opt.id;
                return (
                  <button
                    key={opt.id}
                    type="button"
                    role="radio"
                    aria-checked={isActive}
                    onClick={() => onPeriodChange(opt.id)}
                    className={cn(
                      'relative h-7 shrink-0 cursor-pointer whitespace-nowrap rounded-lg border-0 bg-transparent px-3 text-xs transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring',
                      isActive ? 'font-bold text-foreground' : 'font-semibold text-muted-foreground hover:text-foreground'
                    )}
                  >
                    {isActive && (
                      <motion.span
                        layoutId="dashboard-period-pill"
                        transition={glideSpring}
                        className="absolute inset-0 rounded-lg bg-card shadow-2xs dark:bg-zinc-700"
                      />
                    )}
                    <span className="relative">{t(opt.key)}</span>
                  </button>
                );
              })}
            </div>
          </LayoutGroup>

          <div className="flex min-w-0 items-center sm:w-56">
            <Select value={selectedWarehouseId} onValueChange={onWarehouseChange}>
              <SelectTrigger
                aria-label={t('ui.dashboard.warehouseLabel')}
                className="h-9 gap-2 border-transparent bg-muted text-xs font-semibold shadow-none hover:bg-muted/80"
              >
                <WarehouseIcon size={14} className="shrink-0 text-muted-foreground" aria-hidden />
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {warehouseOptions.map((wh) => (
                  <SelectItem key={wh.id} value={wh.id}>
                    {wh.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
        </div>
      </div>

      {selectedPeriodId === 'custom' && (
        <div className="flex flex-wrap items-center justify-end gap-3">
          <label className="flex items-center gap-2 text-[11px] font-semibold text-muted-foreground">
            <span>{t('ui.dashboard.periodFrom')}</span>
            <Input
              type="date"
              dir="ltr"
              preventAutofill={false}
              value={customDateFrom}
              onChange={(e) => onCustomDateFromChange(e.target.value)}
              className="h-9 w-auto text-xs"
            />
          </label>
          <label className="flex items-center gap-2 text-[11px] font-semibold text-muted-foreground">
            <span>{t('ui.dashboard.periodTo')}</span>
            <Input
              type="date"
              dir="ltr"
              preventAutofill={false}
              value={customDateTo}
              onChange={(e) => onCustomDateToChange(e.target.value)}
              className="h-9 w-auto text-xs"
            />
          </label>
        </div>
      )}
    </section>
  );
}
