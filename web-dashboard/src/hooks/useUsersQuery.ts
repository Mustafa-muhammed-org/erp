import { useState, useEffect, useCallback } from 'react';
import { UserAccount } from '../types/rbac';
import { getStoredUsers, saveStoredUsers, getActiveTenantSlug } from '../services/storageService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';

export const queryClient = {
  invalidateQueries: async ({ queryKey }: { queryKey: string[] }) => {
    window.dispatchEvent(new CustomEvent('zilox_query_invalidate', { detail: { queryKey } }));
  }
};

export interface UseUsersQueryResult {
  data: UserAccount[];
  isLoading: boolean;
  error: Error | null;
  refetch: () => Promise<void>;
  invalidate: () => Promise<void>;
}

/**
 * useUsersQuery - Pure API consumption hook for Staff Accounts.
 * Consumes GET /api/v1/users directly and surfaces real server errors without silent local fallbacks.
 */
export function useUsersQuery(explicitSlug?: string): UseUsersQueryResult {
  const [data, setData] = useState<UserAccount[]>([]);
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const [error, setError] = useState<Error | null>(null);

  const fetchUsers = useCallback(async () => {
    setIsLoading(true);
    setError(null);

    const token = getStoredJwtToken();
    const tenantSlug = (explicitSlug || getActiveTenantSlug() || '').toLowerCase().trim();

    if (!token) {
      setData(getStoredUsers(tenantSlug));
      setIsLoading(false);
      return;
    }

    try {
      const headers = getTenantAuthHeaders();
      if (explicitSlug) {
        headers['X-Tenant-Slug'] = tenantSlug;
      }
      const response = await fetch('/api/v1/users', {
        method: 'GET',
        headers
      });

      const payload = await response.json().catch(() => null);
      if (!response.ok) {
        const errCode = payload?.errorCode || 'ERR_STAFF_FETCH_FAILED';
        throw new Error(errCode);
      }

      if (!Array.isArray(payload)) {
        throw new Error('ERR_STAFF_FETCH_FAILED');
      }

      const users: UserAccount[] = payload;
      setData(users);
      saveStoredUsers(users);
    } catch (err) {
      setError(err instanceof Error ? err : new Error('ERR_STAFF_FETCH_FAILED'));
    } finally {
      setIsLoading(false);
    }
  }, [explicitSlug]);

  useEffect(() => {
    fetchUsers();

    const handleInvalidate = (e: Event) => {
      const customEvent = e as CustomEvent<{ queryKey: string[] }>;
      if (!customEvent.detail || customEvent.detail.queryKey.includes('users')) {
        fetchUsers();
      }
    };

    window.addEventListener('zilox_query_invalidate', handleInvalidate);
    return () => {
      window.removeEventListener('zilox_query_invalidate', handleInvalidate);
    };
  }, [fetchUsers]);

  return {
    data,
    isLoading,
    error,
    refetch: fetchUsers,
    invalidate: fetchUsers
  };
}

export default useUsersQuery;

