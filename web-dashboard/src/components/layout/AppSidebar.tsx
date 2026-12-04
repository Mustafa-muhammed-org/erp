import React, { useEffect, useMemo, useState } from 'react';
import { LayoutGroup, motion, useReducedMotion, type Transition } from 'motion/react';
import {
  LayoutGrid,
  Zap,
  ShoppingCart,
  ShoppingBag,
  Truck,
  Package,
  Box,
  Wallet,
  Settings,
  PanelLeftClose,
  PanelLeftOpen,
  PanelRightClose,
  PanelRightOpen,
  Lock,
  type IconComponent
} from '@/components/shared/icons';
import { Tooltip, TooltipContent, TooltipProvider, TooltipTrigger } from '@/components/ui/tooltip';
import { cn } from '@/lib/utils';
import { NavGroupDef, NavItemDef, NAVIGATION_GROUPS, MAIN_DASHBOARD_ITEM, isFeatureAllowed } from '../../config/navigationSchema';
import { UserProfile } from '../../types/rbac';
import { usePermissions } from '../../hooks/usePermissions';
import { useTenantPlan } from '../../hooks/useTenantPlan';
import { getStoredTransfers } from '../../services/storageService';
import { getTranslation } from '../../lib/i18n';

export interface AppSidebarProps {
  activeNav: string;
  setActiveNav: (nav: string) => void;
  currentUser: UserProfile;
  lang?: 'ar' | 'en';
  /** Collapsed = only the icon rail; expanded = rail + module panel. */
  isCollapsed?: boolean;
  onToggleCollapse?: () => void;
  /** Phones (< 768 px): the sidebar is a drawer opened from the header. */
  isMobileOpen?: boolean;
  onMobileClose?: () => void;
}

/* Inbex motion language (frontend/src/lib/tabMotion.ts). */
const glideSpring: Transition = { type: 'spring', stiffness: 520, damping: 42, mass: 0.9 };

const GROUP_ICONS: Record<NavGroupDef['iconName'], IconComponent> = {
  Zap,
  ShoppingCart,
  ShoppingBag,
  Truck,
  Package,
  Box,
  Wallet,
  Settings
};

const PHONE_QUERY = '(max-width: 767px)';

const isItemActive = (item: NavItemDef, activeNav: string) => activeNav === item.id || activeNav === item.path;

interface RailButtonProps {
  label: string;
  tooltip: string;
  icon: IconComponent;
  isActive: boolean;
  isSelected: boolean;
  side: 'left' | 'right';
  onClick: () => void;
}

function RailButton({ label, tooltip, icon: Icon, isActive, isSelected, side, onClick }: RailButtonProps) {
  const reduceMotion = useReducedMotion();
  return (
    <Tooltip delayDuration={150}>
      <TooltipTrigger asChild>
        <button
          type="button"
          onClick={onClick}
          aria-label={tooltip}
          aria-current={isActive ? 'page' : undefined}
          className="group flex w-full flex-col items-center justify-center px-0.5 py-1 cursor-pointer select-none outline-none active:scale-95 transition-transform"
        >
          <span
            className={cn(
              'relative flex h-9 w-9 items-center justify-center rounded-[10px] transition-colors duration-150',
              'group-focus-visible:ring-2 group-focus-visible:ring-white/70',
              isActive ? 'text-primary' : isSelected ? 'bg-white/20 text-white' : 'text-white hover:bg-white/15'
            )}
          >
            {/* One shared tile that glides between rail items (Inbex rail-active-tile). */}
            {isActive && (
              <motion.span
                layoutId="erp-rail-active-tile"
                aria-hidden
                className="absolute inset-0 rounded-[10px] bg-white shadow-[0_1px_2px_rgba(0,0,0,0.18),0_6px_16px_-6px_rgba(20,0,60,0.45)]"
                transition={reduceMotion ? { duration: 0 } : glideSpring}
              />
            )}
            <motion.span
              className="relative z-10 flex items-center justify-center"
              initial={false}
              animate={isActive && !reduceMotion ? { scale: [0.8, 1.06, 1] } : { scale: 1 }}
              transition={isActive ? { duration: 0.34, times: [0, 0.6, 1], ease: [0.22, 1, 0.36, 1] } : { duration: 0.15 }}
            >
              <Icon size={19} strokeWidth={isActive ? 2.1 : 1.7} />
            </motion.span>
          </span>
          <span
            className={cn(
              'mt-0.5 line-clamp-2 max-w-[62px] text-center text-[9.5px] leading-[1.15] tracking-[-0.04em] transition-colors',
              isActive || isSelected ? 'font-bold text-white' : 'font-medium text-white/75 group-hover:text-white'
            )}
          >
            {label}
          </span>
        </button>
      </TooltipTrigger>
      <TooltipContent side={side} sideOffset={12}>
        {tooltip}
      </TooltipContent>
    </Tooltip>
  );
}

export const AppSidebar: React.FC<AppSidebarProps> = ({
  activeNav,
  setActiveNav,
  currentUser,
  lang = 'ar',
  isCollapsed = false,
  onToggleCollapse,
  isMobileOpen = false,
  onMobileClose
}) => {
  const isAr = lang === 'ar';
  const tooltipSide = isAr ? 'left' : 'right';
  const { hasPermission } = usePermissions(currentUser);
  const { plan, isEntitled, isFeatureVisible, getRequiredPlan, openUpgradeModal } = useTenantPlan();

  const permittedNav = useMemo(() => {
    const isDashboardAllowed =
      hasPermission(MAIN_DASHBOARD_ITEM.requiredPermission) || hasPermission('dashboard.view');
    const isEnterpriseOrSuper = plan === 'Enterprise' || currentUser?.role === 'PlatformSuperAdmin';

    const permittedGroups = NAVIGATION_GROUPS
      .filter(group => isEnterpriseOrSuper || isFeatureAllowed(currentUser?.features, group.requiredFeature))
      .map(group => {
        const permittedItems = group.items.filter(item => {
          if (!hasPermission(item.requiredPermission)) return false;
          // Plan-gated modules: keep visible when locked so user sees upgrade CTA; hide only if entitled AND hidden in Store Customization UI preferences
          if (item.planFeature) {
            return !isEntitled(item.planFeature) || isFeatureVisible(item.planFeature);
          }
          // Enterprise unconditionally unlocks all permissioned modules unless hidden by UI customization
          if (isEnterpriseOrSuper) return true;
          // Keep Warehouses & Racks visible so user can manage primary warehouse
          if (item.id === 'Warehouses & Racks') return true;
          return isFeatureAllowed(currentUser?.features, item.requiredFeature);
        });
        return {
          ...group,
          items: permittedItems
        };
      })
      .filter(group => group.items.length > 0);

    return {
      isDashboardAllowed,
      groups: permittedGroups
    };
  }, [hasPermission, currentUser?.features, currentUser?.role, plan, isEntitled, isFeatureVisible]);

  // Read on every render (the sidebar re-renders on navigation) so the badge stays current.
  const storedTransfers = getStoredTransfers();
  const inTransitTransfersCount = Array.isArray(storedTransfers)
    ? storedTransfers.filter((t: { status?: string }) => t.status === 'In-Transit').length
    : 0;

  const isDashboardActive = activeNav === 'Dashboard' || activeNav === '/' || activeNav === '/dashboard';
  const activeGroupKey = permittedNav.groups.find(g => g.items.some(i => isItemActive(i, activeNav)))?.key ?? null;

  // The panel shows the module the user picked on the rail; it follows navigation
  // when the active page moves to another module (adjusting state during render).
  const [panelGroupKey, setPanelGroupKey] = useState<string | null>(activeGroupKey);
  const [syncedActiveGroupKey, setSyncedActiveGroupKey] = useState<string | null>(activeGroupKey);
  if (activeGroupKey !== syncedActiveGroupKey) {
    setSyncedActiveGroupKey(activeGroupKey);
    if (activeGroupKey) setPanelGroupKey(activeGroupKey);
  }

  // Home has no sub-pages: until a module is picked on the rail, only the rail shows.
  const panelGroup = permittedNav.groups.find(g => g.key === panelGroupKey) ?? null;

  useEffect(() => {
    if (!isMobileOpen || !onMobileClose) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onMobileClose();
    };
    document.addEventListener('keydown', handleKeyDown);
    return () => document.removeEventListener('keydown', handleKeyDown);
  }, [isMobileOpen, onMobileClose]);

  const goHome = () => {
    setPanelGroupKey(null);
    setActiveNav('Dashboard');
    onMobileClose?.();
  };

  const handleGroupClick = (groupKey: string) => {
    // In the phone drawer the panel always shows; the rail only picks the module.
    if (window.matchMedia(PHONE_QUERY).matches) {
      setPanelGroupKey(groupKey);
      return;
    }
    if (groupKey === panelGroup?.key && !isCollapsed) {
      onToggleCollapse?.();
      return;
    }
    setPanelGroupKey(groupKey);
    if (isCollapsed) onToggleCollapse?.();
  };

  const handleItemClick = (item: NavItemDef) => {
    const isPlanLocked = Boolean(item.planFeature && !isEntitled(item.planFeature));
    if (isPlanLocked && item.planFeature) {
      const reqPlan = item.requiredPlan || getRequiredPlan(item.planFeature);
      openUpgradeModal(reqPlan, 'ERR_PLAN_FEATURE_LOCKED', undefined, item.planFeature);
      return;
    }
    setActiveNav(item.id);
    onMobileClose?.();
  };

  const CollapseIcon = isAr
    ? (isCollapsed ? PanelRightOpen : PanelRightClose)
    : (isCollapsed ? PanelLeftOpen : PanelLeftClose);
  const collapseLabel = isCollapsed
    ? getTranslation(lang, 'ui.sidebar.expand')
    : getTranslation(lang, 'ui.sidebar.collapse');

  const tenantName = currentUser?.tenantName?.trim() || getTranslation(lang, 'ui.brand.name');
  const tenantInitial = Array.from(tenantName)[0] ?? '';
  const PanelIcon = panelGroup ? GROUP_ICONS[panelGroup.iconName] ?? Package : Package;

  const showPanel = Boolean(panelGroup) && (!isCollapsed || isMobileOpen);

  return (
    <TooltipProvider>
      {isMobileOpen && (
        <div
          aria-hidden
          onClick={onMobileClose}
          className="fixed inset-0 z-[110] bg-black/50 backdrop-blur-[2px] md:hidden animate-soft-zoom"
        />
      )}
      <aside
        id="app-sidebar"
        className={cn(
          'relative z-30 flex h-full shrink-0 gap-2',
          'max-md:fixed max-md:inset-y-0 max-md:start-0 max-md:z-[120] max-md:h-dvh max-md:p-2',
          isMobileOpen ? 'max-md:animate-soft-zoom' : 'max-md:hidden'
        )}
      >
        {/* ── Icon rail (Inbex: slim brand-gradient rail with a gliding active tile) ── */}
        <nav
          aria-label={getTranslation(lang, 'ui.sidebar.railHint')}
          className="sidebar-brand-gradient flex h-full w-[66px] shrink-0 flex-col items-center rounded-2xl px-0.5 py-3"
        >
          <Tooltip delayDuration={150}>
            <TooltipTrigger asChild>
              <button
                type="button"
                onClick={goHome}
                aria-label={tenantName}
                className="mb-3 flex h-9 w-9 shrink-0 items-center justify-center rounded-[11px] bg-white/20 text-[15px] font-black text-white ring-1 ring-white/25 backdrop-blur-sm cursor-pointer transition-transform hover:scale-105 active:scale-95"
              >
                {tenantInitial}
              </button>
            </TooltipTrigger>
            <TooltipContent side={tooltipSide} sideOffset={12}>
              {tenantName}
            </TooltipContent>
          </Tooltip>

          <div className="flex w-full min-h-0 flex-1 flex-col items-center gap-0.5 overflow-y-auto overflow-x-hidden [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
            <LayoutGroup id="erp-rail">
              {permittedNav.isDashboardAllowed && (
                <RailButton
                  label={getTranslation(lang, 'ui.sidebar.homeShort')}
                  tooltip={getTranslation(lang, 'ui.sidebar.mainDashboard')}
                  icon={LayoutGrid}
                  isActive={isDashboardActive}
                  isSelected={false}
                  side={tooltipSide}
                  onClick={goHome}
                />
              )}
              {permittedNav.groups.map(group => {
                const title = isAr ? group.titleAr : group.titleEn;
                return (
                  <RailButton
                    key={group.key}
                    label={title}
                    tooltip={title}
                    icon={GROUP_ICONS[group.iconName] ?? Package}
                    isActive={group.key === activeGroupKey}
                    isSelected={!isCollapsed && group.key === panelGroup?.key && group.key !== activeGroupKey}
                    side={tooltipSide}
                    onClick={() => handleGroupClick(group.key)}
                  />
                );
              })}
            </LayoutGroup>
          </div>

          {onToggleCollapse && panelGroup && (
            <Tooltip delayDuration={150}>
              <TooltipTrigger asChild>
                <button
                  type="button"
                  onClick={onToggleCollapse}
                  aria-label={collapseLabel}
                  aria-expanded={!isCollapsed}
                  aria-controls="app-module-panel"
                  className="mt-2 flex h-9 w-9 shrink-0 items-center justify-center rounded-[10px] max-md:hidden text-zinc-800 transition-colors hover:bg-black/[0.08] dark:text-white dark:hover:bg-white/15 cursor-pointer active:scale-95"
                >
                  <CollapseIcon size={18} strokeWidth={1.8} />
                </button>
              </TooltipTrigger>
              <TooltipContent side={tooltipSide} sideOffset={12}>
                {collapseLabel}
              </TooltipContent>
            </Tooltip>
          )}
        </nav>

        {/* ── Module panel: the selected module's pages ── */}
        {showPanel && panelGroup && (
          <div
            id="app-module-panel"
            className={cn(
              'flex h-full w-[232px] shrink-0 flex-col overflow-hidden rounded-2xl border border-border bg-card/80 shadow-card backdrop-blur-xl animate-soft-zoom',
              'max-md:w-[min(232px,calc(100vw-96px))] max-md:bg-card max-md:shadow-elevated'
            )}
          >
            <div className="flex items-center gap-2.5 border-b border-border px-3.5 py-3">
              <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-[10px] bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-300">
                <PanelIcon size={17} strokeWidth={1.9} />
              </span>
              <div className="min-w-0 flex-1">
                <p className="truncate text-sm font-bold text-foreground">
                  {isAr ? panelGroup.titleAr : panelGroup.titleEn}
                </p>
                <p className="text-[11px] font-medium text-muted-foreground tabular-nums">
                  {panelGroup.items.length}
                </p>
              </div>
            </div>

            <div className="flex-1 overflow-y-auto p-2">
              <LayoutGroup id={`erp-panel-${panelGroup.key}`}>
                <div className="flex flex-col gap-0.5">
                  {panelGroup.items.map(item => {
                    const active = isItemActive(item, activeNav);
                    const isPlanLocked = Boolean(item.planFeature && !isEntitled(item.planFeature));
                    const reqPlan = item.requiredPlan || (item.planFeature ? getRequiredPlan(item.planFeature) : 'Pro');
                    const planPillLabel =
                      reqPlan === 'Enterprise'
                        ? getTranslation(lang, 'plans.tiers.Enterprise.shortName')
                        : getTranslation(lang, 'plans.tiers.Business.shortName');
                    const badgeContent =
                      item.id === 'Transfers & In-Transit' && !isPlanLocked
                        ? inTransitTransfersCount > 0
                          ? String(inTransitTransfersCount)
                          : null
                        : isAr
                          ? item.badge
                          : item.badgeEn || item.badge;

                    return (
                      <button
                        key={item.id}
                        type="button"
                        onClick={() => handleItemClick(item)}
                        aria-current={active && !isPlanLocked ? 'page' : undefined}
                        className={cn(
                          'group relative flex w-full items-center justify-between gap-2 rounded-xl px-3 py-2 text-start text-[13px] transition-colors cursor-pointer outline-none focus-visible:ring-2 focus-visible:ring-ring',
                          isPlanLocked
                            ? 'font-medium text-muted-foreground/80 hover:bg-muted hover:text-foreground'
                            : active
                              ? 'font-semibold text-primary dark:text-indigo-300'
                              : 'font-medium text-muted-foreground hover:bg-muted hover:text-foreground'
                        )}
                      >
                        {active && !isPlanLocked && (
                          <motion.span
                            layoutId="erp-panel-active-pill"
                            aria-hidden
                            className="absolute inset-0 rounded-xl bg-primary/10 ring-1 ring-inset ring-primary/15 dark:bg-primary/25 dark:ring-primary/40"
                            transition={glideSpring}
                          />
                        )}
                        <span className="relative z-10 flex min-w-0 items-center gap-2.5">
                          <span
                            className={cn(
                              'h-1.5 w-1.5 shrink-0 rounded-full transition-colors',
                              active && !isPlanLocked ? 'bg-primary dark:bg-indigo-300' : 'bg-muted-foreground/40 group-hover:bg-foreground/50'
                            )}
                          />
                          <span className="truncate">{isAr ? item.titleAr : item.titleEn}</span>
                        </span>
                        {isPlanLocked ? (
                          <span className="relative z-10 inline-flex shrink-0 items-center gap-1 rounded-full border border-border bg-muted px-1.5 py-0.5 text-[10px] font-bold text-muted-foreground">
                            <Lock size={10} className="shrink-0" />
                            <span>{planPillLabel}</span>
                          </span>
                        ) : badgeContent ? (
                          <span className={cn('nav-sub-badge relative z-10 shrink-0', item.badgeClass)}>
                            {badgeContent}
                          </span>
                        ) : null}
                      </button>
                    );
                  })}
                </div>
              </LayoutGroup>
            </div>
          </div>
        )}
      </aside>
    </TooltipProvider>
  );
};

export default AppSidebar;
