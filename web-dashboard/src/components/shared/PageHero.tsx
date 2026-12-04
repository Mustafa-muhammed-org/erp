import type { ReactNode } from 'react';
import type { IconComponent } from '@/components/shared/icons';
import { cn } from '@/lib/utils';

interface PageHeroProps {
  icon: IconComponent;
  title: string;
  subtitle?: ReactNode;
  /** Primary and secondary actions; use `heroPrimaryButton` / `heroGhostButton` from page-hero-styles. */
  actions?: ReactNode;
  /** Scope controls under the title (warehouse pills, period switcher). */
  children?: ReactNode;
  className?: string;
}

/**
 * Top of a module screen, in the clean Inbex language: the screen title and its actions on a
 * neutral surface, with the controls that scope everything below it underneath.
 */
export default function PageHero({ icon: Icon, title, subtitle, actions, children, className }: PageHeroProps) {
  return (
    <section className={cn('flex flex-col gap-4', className)}>
      <div className="flex flex-wrap items-center justify-between gap-x-6 gap-y-3">
        <div className="flex min-w-0 items-center gap-3">
          <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl border border-primary/20 bg-primary/10 text-primary dark:bg-primary/20 dark:text-indigo-300">
            <Icon size={18} />
          </span>
          <div className="min-w-0">
            <h2 className="m-0 truncate text-lg font-extrabold tracking-[-0.02em] text-foreground">{title}</h2>
            {subtitle && <p className="m-0 mt-0.5 max-w-[70ch] text-[11px] leading-relaxed text-muted-foreground">{subtitle}</p>}
          </div>
        </div>

        {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
      </div>

      {children}
    </section>
  );
}

interface LeadPanelProps {
  children: ReactNode;
  className?: string;
}

/**
 * The one loud tile of a module screen: the headline figure on the brand gradient, matching the
 * lead KPI on the home screen. Content inside uses white-on-indigo text.
 */
export function LeadPanel({ children, className }: LeadPanelProps) {
  return (
    <section
      className={cn(
        'flex min-w-0 flex-col gap-3 rounded-2xl border border-transparent bg-gradient-to-br from-primary to-indigo-800 p-[18px] text-white',
        className
      )}
    >
      {children}
    </section>
  );
}
