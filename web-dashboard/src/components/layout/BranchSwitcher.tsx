import React from 'react';
import { Building2, Check, ChevronDown, Globe2, Settings } from '@/components/shared/icons';
import { useBranch } from '../../context/BranchContext';
import { usePermissions } from '../../hooks/usePermissions';
import { getTranslation } from '../../lib/i18n';

interface BranchSwitcherProps {
  lang: 'ar' | 'en';
  isOpen: boolean;
  onToggle: () => void;
  onSelectBranch: (branchId: string, label: string) => void;
  canManageBranches?: boolean;
  onOpenBranchesSettings?: () => void;
  assignedWarehouseLabel?: string;
}

export const BranchSwitcher: React.FC<BranchSwitcherProps> = ({
  lang,
  isOpen,
  onToggle,
  onSelectBranch,
  canManageBranches = false,
  onOpenBranchesSettings,
  assignedWarehouseLabel,
}) => {
  const { branches, activeBranchId, activeBranch, allBranchesAllowed, isAllBranchesMode, switchBranch } =
    useBranch();
  const { role, currentUser } = usePermissions();

  const isSingleScopeStorekeeper = role === 'Storekeeper' && !currentUser?.allBranches;

  if (isSingleScopeStorekeeper) {
    const staticLabel =
      assignedWarehouseLabel ||
      currentUser?.branchName ||
      (activeBranch ? activeBranch.name : branches[0]?.name) ||
      '';
    if (!staticLabel) return null;

    return (
      <div
        className="dropdown-pill flex items-center gap-2 border border-border bg-card/80 text-foreground cursor-default select-none"
        title={getTranslation(lang, 'header.assignedWarehouseTooltip')}
        data-testid="assigned-warehouse-static-badge"
      >
        <Building2 size={14} className="text-primary shrink-0" />
        <span className="truncate max-w-[200px] text-xs font-bold" dir="auto">
          {staticLabel}
        </span>
      </div>
    );
  }

  if (branches.length === 0 && !allBranchesAllowed) {
    return null;
  }

  const allLabel = getTranslation(lang, 'header.allBranches');
  const currentLabel = isAllBranchesMode
    ? allLabel
    : activeBranch
      ? `${activeBranch.code} — ${activeBranch.name}`
      : branches[0]
        ? `${branches[0].code} — ${branches[0].name}`
        : getTranslation(lang, 'header.selectBranch');

  const handleChoose = (branchId: string, label: string) => {
    switchBranch(branchId);
    onSelectBranch(branchId, label);
  };

  return (
    <div className="dropdown-container relative">
      <button
        type="button"
        onClick={onToggle}
        title={getTranslation(lang, 'header.activeBranchTooltip')}
        className="dropdown-pill flex items-center gap-2 border border-border bg-card hover:bg-muted/60 text-foreground transition-colors"
      >
        {isAllBranchesMode ? (
          <Globe2 size={14} className="text-primary shrink-0" />
        ) : (
          <Building2 size={14} className="text-primary shrink-0" />
        )}
        <span className="truncate max-w-[180px] text-xs font-bold" dir="auto">
          {currentLabel}
        </span>
        <ChevronDown size={14} className="chevron-muted shrink-0" />
      </button>

      {isOpen && (
        <div
          className="dropdown-menu-floating glass-panel fade-in min-w-[240px] max-w-[300px] p-1.5 rounded-xl border border-border shadow-xl"
          role="menu"
        >
          <div className="px-2.5 py-1.5 text-[11px] font-bold text-muted-foreground flex items-center justify-between">
            <span>{getTranslation(lang, 'header.branchSwitcherTitle')}</span>
            {canManageBranches && onOpenBranchesSettings && (
              <button
                type="button"
                onClick={() => onOpenBranchesSettings()}
                className="inline-flex items-center gap-1 text-primary hover:underline text-[11px] font-semibold"
              >
                <Settings size={11} />
                <span>{getTranslation(lang, 'header.manageBranches')}</span>
              </button>
            )}
          </div>

          <div className="my-1 border-t border-border/60" />

          {allBranchesAllowed && (
            <button
              type="button"
              onClick={() => handleChoose('ALL', allLabel)}
              className={`w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-lg text-start text-xs font-semibold transition-colors ${
                isAllBranchesMode
                  ? 'bg-primary/10 text-primary'
                  : 'text-foreground hover:bg-muted/60'
              }`}
            >
              <span className="flex items-center gap-2 min-w-0">
                <Globe2 size={14} className="shrink-0" />
                <span className="truncate">{allLabel}</span>
              </span>
              {isAllBranchesMode && <Check size={14} className="shrink-0 text-primary" />}
            </button>
          )}

          <div className="max-h-[260px] overflow-y-auto space-y-0.5 mt-0.5">
            {branches.map((branch) => {
              const selected = !isAllBranchesMode && activeBranchId === branch.id;
              const display = `${branch.code} — ${branch.name}`;
              return (
                <button
                  key={branch.id}
                  type="button"
                  onClick={() => handleChoose(branch.id, display)}
                  className={`w-full flex items-center justify-between gap-2 px-2.5 py-2 rounded-lg text-start text-xs font-semibold transition-colors ${
                    selected ? 'bg-primary/10 text-primary' : 'text-foreground hover:bg-muted/60'
                  }`}
                >
                  <span className="flex items-center gap-2 min-w-0">
                    <span
                      className="px-1.5 py-0.5 rounded bg-muted text-muted-foreground font-mono text-[10px] font-bold shrink-0"
                      dir="ltr"
                    >
                      {branch.code}
                    </span>
                    <span className="truncate" dir="auto">
                      {branch.name}
                    </span>
                    {branch.isMainBranch && (
                      <span className="px-1.5 py-0.5 rounded-full bg-emerald-500/10 text-emerald-600 dark:text-emerald-400 text-[10px] font-bold shrink-0">
                        {getTranslation(lang, 'branches.mainBadge')}
                      </span>
                    )}
                  </span>
                  {selected && <Check size={14} className="shrink-0 text-primary" />}
                </button>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
};
