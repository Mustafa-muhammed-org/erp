/**
 * Control styles for the module page header (PageHero). Kept in a plain module so PageHero.tsx
 * only exports components (fast refresh).
 */
export const heroPrimaryButton =
  'inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-xl border-0 bg-primary px-3.5 text-xs font-bold text-primary-foreground shadow-2xs transition-[transform,background-color] duration-200 ease-out-quint hover:bg-primary/90 active:scale-[0.98] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-60';

export const heroGhostButton =
  'inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-xl border border-border bg-card px-3 text-xs font-semibold text-foreground shadow-2xs transition-[transform,background-color] duration-200 ease-out-quint hover:bg-muted active:scale-[0.98] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-60';

/** Pill used for header filters (warehouses, statuses). Pair with `heroPillActive` when selected. */
export const heroPill =
  'inline-flex h-8 shrink-0 cursor-pointer items-center gap-1.5 rounded-full border border-border bg-card px-3 text-xs font-semibold text-muted-foreground transition-colors duration-150 hover:bg-muted hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring';

export const heroPillActive =
  'border-primary/30 bg-primary/10 text-primary hover:bg-primary/10 hover:text-primary dark:bg-primary/25 dark:text-indigo-300 dark:hover:text-indigo-300';
