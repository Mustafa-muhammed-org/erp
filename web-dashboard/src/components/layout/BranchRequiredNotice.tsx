import React from 'react';
import { Building2, ArrowRightLeft } from '@/components/shared/icons';
import { useBranch } from '../../context/BranchContext';
import { getTranslation } from '../../lib/i18n';

interface BranchRequiredNoticeProps {
  lang?: 'ar' | 'en';
  title?: string;
  description?: string;
}

export const BranchRequiredNotice: React.FC<BranchRequiredNoticeProps> = ({
  lang = 'ar',
  title,
  description,
}) => {
  const { branches, switchBranch } = useBranch();
  const resolvedTitle = title || getTranslation(lang, 'branches.selectBranchRequiredTitle');
  const resolvedDesc = description || getTranslation(lang, 'branches.selectBranchRequiredDesc');

  return (
    <div className="max-w-2xl mx-auto my-10 rounded-2xl border border-amber-200 dark:border-amber-800/60 bg-amber-50/70 dark:bg-amber-950/20 p-6 shadow-sm">
      <div className="flex items-start gap-4">
        <div className="w-11 h-11 rounded-xl bg-amber-100 dark:bg-amber-900/40 text-amber-700 dark:text-amber-300 flex items-center justify-center shrink-0">
          <Building2 className="w-5 h-5" />
        </div>
        <div className="flex-1 min-w-0">
          <h3 className="text-base font-bold text-slate-900 dark:text-slate-100">
            {resolvedTitle}
          </h3>
          <p className="mt-1.5 text-sm text-slate-600 dark:text-slate-300 leading-relaxed">
            {resolvedDesc}
          </p>

          {branches.length > 0 && (
            <div className="mt-4 flex flex-wrap gap-2">
              {branches.map((branch) => (
                <button
                  key={branch.id}
                  type="button"
                  onClick={() => switchBranch(branch.id)}
                  className="inline-flex items-center gap-2 px-3.5 py-2 rounded-xl bg-white dark:bg-slate-900 border border-slate-200 dark:border-slate-700 text-xs font-bold text-slate-800 dark:text-slate-100 hover:border-blue-500 hover:text-blue-600 dark:hover:text-blue-400 transition-colors shadow-xs"
                >
                  <ArrowRightLeft className="w-3.5 h-3.5" />
                  <span dir="ltr">{branch.code}</span>
                  <span>—</span>
                  <span>{branch.name}</span>
                </button>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  );
};
