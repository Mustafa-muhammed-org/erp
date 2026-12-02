import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import {
  clearActiveBranchId,
  getActiveBranchId,
  getStoredJwtToken,
  setActiveBranchId,
} from '../lib/api-client';
import { BranchSummaryOption } from '../types/rbac';
import { fetchMyBranches } from '../services/branchService';

interface BranchContextValue {
  branches: BranchSummaryOption[];
  activeBranchId: string; // concrete branch UUID or 'ALL'
  branchRevision: number;
  activeBranch: BranchSummaryOption | null;
  allBranchesAllowed: boolean;
  isAllBranchesMode: boolean;
  isLoading: boolean;
  errorCode: string | null;
  switchBranch: (branchId: string) => void;
  reloadBranches: () => Promise<void>;
}

const BranchContext = createContext<BranchContextValue | null>(null);

export const BranchProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [branches, setBranches] = useState<BranchSummaryOption[]>([]);
  const [allBranchesAllowed, setAllBranchesAllowed] = useState<boolean>(false);
  const [activeBranchId, setActiveBranchState] = useState<string>(() => getActiveBranchId() || '');
  const [branchRevision, setBranchRevision] = useState<number>(0);
  const [isLoading, setIsLoading] = useState<boolean>(false);
  const [errorCode, setErrorCode] = useState<string | null>(null);

  const reloadBranches = useCallback(async () => {
    const token = getStoredJwtToken();
    if (!token) {
      setBranches([]);
      setAllBranchesAllowed(false);
      setActiveBranchState('');
      setErrorCode(null);
      return;
    }

    setIsLoading(true);
    try {
      const data = await fetchMyBranches();
      const loaded = Array.isArray(data?.branches) ? data.branches : [];
      const canAll = Boolean(data?.allBranches);
      setBranches(loaded);
      setAllBranchesAllowed(canAll);
      setErrorCode(null);

      const stored = getActiveBranchId();
      const isStoredValid =
        (stored === 'ALL' && canAll) ||
        (Boolean(stored) && loaded.some((b) => b.id === stored));

      if (isStoredValid && stored) {
        setActiveBranchState(stored);
      } else {
        const fallback =
          data?.defaultBranchId && loaded.some((b) => b.id === data.defaultBranchId)
            ? data.defaultBranchId
            : loaded[0]?.id || (canAll ? 'ALL' : '');

        setActiveBranchState(fallback);
        if (fallback) {
          setActiveBranchId(fallback);
        } else {
          clearActiveBranchId();
        }
      }
    } catch (err: any) {
      setErrorCode(typeof err?.errorCode === 'string' ? err.errorCode : 'ERR_UNKNOWN');
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void reloadBranches();

    const handleAuthChanged = () => {
      void reloadBranches();
    };
    const handleBranchChanged = (e: Event) => {
      const detailId = (e as CustomEvent<{ branchId?: string | null }>)?.detail?.branchId;
      if (detailId !== undefined) {
        setActiveBranchState(detailId || '');
        setBranchRevision((r) => r + 1);
      }
    };

    window.addEventListener('zilox_auth_changed', handleAuthChanged);
    window.addEventListener('zilox_branches_mutated', handleAuthChanged);
    window.addEventListener('zilox_branch_changed', handleBranchChanged);
    return () => {
      window.removeEventListener('zilox_auth_changed', handleAuthChanged);
      window.removeEventListener('zilox_branches_mutated', handleAuthChanged);
      window.removeEventListener('zilox_branch_changed', handleBranchChanged);
    };
  }, [reloadBranches]);

  const switchBranch = useCallback(
    (nextBranchId: string) => {
      const normalized = nextBranchId.trim();
      if (normalized === 'ALL') {
        if (!allBranchesAllowed) return;
        setActiveBranchState('ALL');
        setActiveBranchId('ALL');
        return;
      }

      if (branches.some((b) => b.id === normalized)) {
        setActiveBranchState(normalized);
        setActiveBranchId(normalized);
      }
    },
    [allBranchesAllowed, branches]
  );

  const activeBranch = useMemo(
    () => branches.find((b) => b.id === activeBranchId) || null,
    [branches, activeBranchId]
  );

  const isAllBranchesMode = activeBranchId === 'ALL';

  const value = useMemo<BranchContextValue>(
    () => ({
      branches,
      activeBranchId,
      branchRevision,
      activeBranch,
      allBranchesAllowed,
      isAllBranchesMode,
      isLoading,
      errorCode,
      switchBranch,
      reloadBranches,
    }),
    [
      branches,
      activeBranchId,
      branchRevision,
      activeBranch,
      allBranchesAllowed,
      isAllBranchesMode,
      isLoading,
      errorCode,
      switchBranch,
      reloadBranches,
    ]
  );

  return <BranchContext.Provider value={value}>{children}</BranchContext.Provider>;
};

export function useBranch(): BranchContextValue {
  const ctx = useContext(BranchContext);
  if (!ctx) {
    throw new Error('useBranch must be used within a BranchProvider');
  }
  return ctx;
}
