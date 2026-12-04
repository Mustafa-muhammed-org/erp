import React from 'react';
import {
  Building2,
  Users,
  Layers,
  CircleDollarSign,
  Activity,
  LogOut,
  ShieldCheck,
  Globe,
  Sun,
  Moon
} from '@/components/shared/icons';
import { UserProfile } from '../types/rbac';
import { getTranslation } from '../lib/i18n';

export type SaasAdminTab =
  | 'tenants'
  | 'users'
  | 'plans'
  | 'billing'
  | 'health';

interface SaasAdminLayoutProps {
  activeTab: SaasAdminTab;
  onTabChange: (tab: SaasAdminTab) => void;
  currentUser: UserProfile;
  onLogout: () => void;
  lang: 'ar' | 'en';
  onToggleLang: () => void;
  theme: 'dark' | 'light';
  onToggleTheme: () => void;
  children: React.ReactNode;
}

export default function SaasAdminLayout({
  activeTab,
  onTabChange,
  currentUser,
  onLogout,
  lang,
  onToggleLang,
  theme,
  onToggleTheme,
  children
}: SaasAdminLayoutProps) {
  const isAr = lang === 'ar';
  const t = (key: string) => getTranslation(lang, `superAdmin.${key}`);

  const navItems: {
    id: SaasAdminTab;
    label: string;
    icon: React.ComponentType<{ size?: number; className?: string }>;
    badge?: string;
  }[] = [
    {
      id: 'tenants',
      label: t('nav.tenants'),
      icon: Building2,
      badge: t('nav.tenantsBadge')
    },
    {
      id: 'users',
      label: t('nav.users'),
      icon: Users,
      badge: t('nav.usersBadge')
    },
    {
      id: 'plans',
      label: t('nav.plans'),
      icon: Layers
    },
    {
      id: 'billing',
      label: t('nav.billing'),
      icon: CircleDollarSign
    },
    {
      id: 'health',
      label: t('nav.health'),
      icon: Activity,
      badge: t('nav.healthBadge')
    }
  ];

  const cleanAdminDisplayName = (currentUser.fullName || currentUser.username || '')
    .replace(/\s*\([^)]*Owner[^)]*\)\s*/gi, '')
    .replace(/\s*\([^)]*مالك[^)]*\)\s*/gi, '')
    .trim();

  const activeNavTitle =
    navItems.find((n) => n.id === activeTab)?.label || t('nav.tenants');

  return (
    <div
      dir={isAr ? 'rtl' : 'ltr'}
      className="min-h-screen flex bg-slate-50 text-slate-900 dark:bg-zinc-950 dark:text-zinc-100"
      style={{ fontFamily: "'Thmanyah Sans', system-ui, sans-serif" }}
    >
      {/* 260px Clean Sidebar */}
      <aside className="w-[260px] shrink-0 bg-white dark:bg-zinc-900 border-e border-slate-200 dark:border-zinc-800 flex flex-col z-30">
        {/* Brand Header */}
        <div className="px-4 py-5 border-b border-slate-200 dark:border-zinc-800 flex items-center gap-3">
          <div className="w-10 h-10 rounded-xl bg-blue-600 text-white flex items-center justify-center shrink-0 shadow-xs">
            <ShieldCheck size={20} />
          </div>
          <div className="min-w-0">
            <div className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 truncate">
              {t('brand.title')}
            </div>
            <span className="inline-flex items-center mt-1 px-2 py-0.5 rounded-full text-[11px] font-bold bg-blue-50 text-blue-700 border border-blue-200 dark:bg-blue-950/60 dark:text-blue-300 dark:border-blue-800">
              {t('brand.badge')}
            </span>
          </div>
        </div>

        {/* Navigation Links */}
        <nav className="flex-1 p-3 space-y-1 overflow-y-auto">
          <div className="px-2.5 py-1.5 text-[11px] font-bold text-slate-400 dark:text-zinc-500">
            {t('brand.navGroupTitle')}
          </div>

          {navItems.map((item) => {
            const Icon = item.icon;
            const isSelected = activeTab === item.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => onTabChange(item.id)}
                className={`w-full flex items-center justify-between gap-2 px-3 py-2.5 rounded-xl text-[13px] transition-colors cursor-pointer text-start ${
                  isSelected
                    ? 'bg-blue-50 text-blue-700 font-bold border border-blue-200/80 dark:bg-blue-950/50 dark:text-blue-300 dark:border-blue-800/70'
                    : 'text-slate-600 hover:bg-slate-100 hover:text-slate-900 font-medium border border-transparent dark:text-zinc-400 dark:hover:bg-zinc-800/70 dark:hover:text-zinc-100'
                }`}
              >
                <span className="flex items-center gap-2.5 min-w-0">
                  <Icon
                    size={17}
                    className={
                      isSelected
                        ? 'text-blue-600 dark:text-blue-400 shrink-0'
                        : 'text-slate-400 dark:text-zinc-500 shrink-0'
                    }
                  />
                  <span className="truncate">{item.label}</span>
                </span>
                {item.badge && (
                  <span
                    className={`px-2 py-0.5 rounded-full text-[10px] font-bold shrink-0 ${
                      isSelected
                        ? 'bg-blue-600 text-white'
                        : 'bg-slate-100 text-slate-600 dark:bg-zinc-800 dark:text-zinc-400'
                    }`}
                  >
                    {item.badge}
                  </span>
                )}
              </button>
            );
          })}
        </nav>

        {/* Bottom Profile Card */}
        <div className="p-3.5 border-t border-slate-200 dark:border-zinc-800 bg-slate-50/70 dark:bg-zinc-900/80">
          <div className="flex items-center justify-between gap-2">
            <div className="flex items-center gap-2.5 min-w-0">
              <div className="w-9 h-9 rounded-xl bg-blue-50 border border-blue-200 text-blue-700 dark:bg-blue-950/60 dark:border-blue-800 dark:text-blue-300 flex items-center justify-center shrink-0 font-bold text-xs">
                <ShieldCheck size={16} />
              </div>
              <div className="min-w-0">
                <div className="text-xs font-bold text-slate-900 dark:text-zinc-100 truncate">
                  {cleanAdminDisplayName}
                </div>
                <div className="text-[11px] font-semibold text-blue-600 dark:text-blue-400 truncate">
                  {t('brand.roleSubtitle')}
                </div>
              </div>
            </div>

            <button
              type="button"
              onClick={onLogout}
              title={t('brand.logout')}
              aria-label={t('brand.logout')}
              className="p-2 rounded-lg border border-slate-200 dark:border-zinc-700 text-rose-600 hover:bg-rose-50 dark:text-rose-400 dark:hover:bg-rose-950/40 transition-colors cursor-pointer shrink-0"
            >
              <LogOut size={15} />
            </button>
          </div>
        </div>
      </aside>

      {/* Main Viewport */}
      <div className="flex-1 flex flex-col min-w-0">
        {/* Sticky Top Header */}
        <header className="h-16 bg-white/95 dark:bg-zinc-900/95 backdrop-blur border-b border-slate-200 dark:border-zinc-800 px-6 flex items-center justify-between gap-4 sticky top-0 z-20">
          <div className="flex items-center gap-3 min-w-0">
            <h1 className="text-sm font-extrabold text-slate-900 dark:text-zinc-100 truncate m-0">
              {activeNavTitle}
            </h1>
            <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-bold bg-emerald-50 text-emerald-700 border border-emerald-200 dark:bg-emerald-950/50 dark:text-emerald-300 dark:border-emerald-800 shrink-0">
              <span className="w-1.5 h-1.5 rounded-full bg-emerald-500" />
              <span>{t('brand.clusterHealthy')}</span>
            </span>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onToggleLang}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-800 text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-700 text-xs font-semibold transition-colors cursor-pointer"
            >
              <Globe size={14} />
              <span>{t('brand.switchLang')}</span>
            </button>

            <button
              type="button"
              onClick={onToggleTheme}
              title={t('brand.toggleTheme')}
              aria-label={t('brand.toggleTheme')}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-slate-200 dark:border-zinc-700 bg-white dark:bg-zinc-800 text-slate-700 dark:text-zinc-200 hover:bg-slate-50 dark:hover:bg-zinc-700 text-xs font-semibold transition-colors cursor-pointer"
            >
              {theme === 'dark' ? <Sun size={14} /> : <Moon size={14} />}
              <span>{theme === 'dark' ? t('brand.lightMode') : t('brand.darkMode')}</span>
            </button>
          </div>
        </header>

        {/* Scrollable Content */}
        <main className="flex-1 p-6 overflow-y-auto">
          {children}
        </main>
      </div>
    </div>
  );
}
