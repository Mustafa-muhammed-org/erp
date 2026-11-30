import { useState } from 'react';
import { queryClient } from './useUsersQuery';
import { deleteUserAccount, toggleUserStatus } from '../services/storageService';
import { getStoredJwtToken, getTenantAuthHeaders } from '../lib/api-client';

export function useDeleteStaffMutation() {
  const [isDeleting, setIsDeleting] = useState(false);

  const mutateAsync = async (userId: string): Promise<boolean> => {
    setIsDeleting(true);
    const token = getStoredJwtToken();

    try {
      if (!token) {
        deleteUserAccount(userId);
        await queryClient.invalidateQueries({ queryKey: ['users'] });
        return true;
      }

      const response = await fetch(`/api/v1/users/${encodeURIComponent(userId)}`, {
        method: 'DELETE',
        headers: getTenantAuthHeaders()
      });

      const payload = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(payload?.errorCode || 'ERR_STAFF_DELETE_FAILED');
      }

      deleteUserAccount(userId);
      await queryClient.invalidateQueries({ queryKey: ['users'] });
      return true;
    } finally {
      setIsDeleting(false);
    }
  };

  return { mutateAsync, isDeleting };
}

export function useToggleStaffStatusMutation() {
  const [isUpdating, setIsUpdating] = useState(false);

  const mutateAsync = async (userId: string): Promise<boolean> => {
    setIsUpdating(true);
    const token = getStoredJwtToken();

    try {
      if (!token) {
        const nextStatus = toggleUserStatus(userId);
        await queryClient.invalidateQueries({ queryKey: ['users'] });
        return nextStatus;
      }

      const response = await fetch(`/api/v1/users/${encodeURIComponent(userId)}/status`, {
        method: 'PATCH',
        headers: getTenantAuthHeaders()
      });

      const payload = await response.json().catch(() => null);
      if (!response.ok) {
        throw new Error(payload?.errorCode || 'ERR_STAFF_STATUS_FAILED');
      }

      const nextStatus = typeof payload?.isActive === 'boolean' ? payload.isActive : toggleUserStatus(userId);
      await queryClient.invalidateQueries({ queryKey: ['users'] });
      return nextStatus;
    } finally {
      setIsUpdating(false);
    }
  };

  return { mutateAsync, isUpdating };
}

