import React, { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  HttpTransportType,
  LogLevel,
} from '@microsoft/signalr';
import { getStoredJwtToken, performImmediateLockout } from '../lib/api-client';

export type RealtimeEventType =
  | 'INVENTORY_UPDATED'
  | 'INVOICE_OR_TREASURY_UPDATED'
  | 'LOYALTY_UPDATED'
  | 'ENTITLEMENTS_UPDATED'
  | 'PREP_ORDER_CREATED'
  | 'PREP_ORDER_UPDATED'
  | 'PREP_ORDER_CANCELLED'
  | 'PREP_ORDER_PREPARED'
  | 'PREP_ORDER_HANDED_OVER'
  | 'RETURN_ARRIVED'
  | 'FORCE_LOGOUT';

export interface ZiloxRealtimeEventPayload {
  eventType: RealtimeEventType | string;
  entityId?: string | null;
  timestamp: string;
  warehouseId?: string | null;
  referenceNumber?: string | null;
  itemCount?: number | null;
  reason?: string | null;
}

export type RealtimeConnectionStatus =
  | 'disconnected'
  | 'connecting'
  | 'connected'
  | 'reconnecting';

interface ZiloxRealtimeContextValue {
  status: RealtimeConnectionStatus;
  inventoryVersion: number;
  financeVersion: number;
  loyaltyVersion: number;
  entitlementsVersion: number;
  warehouseVersion: number;
  lastEvent: ZiloxRealtimeEventPayload | null;
  lastWarehouseEvent: ZiloxRealtimeEventPayload | null;
  reconnect: () => void;
}

const ZiloxRealtimeContext = createContext<ZiloxRealtimeContextValue>({
  status: 'disconnected',
  inventoryVersion: 0,
  financeVersion: 0,
  loyaltyVersion: 0,
  entitlementsVersion: 0,
  warehouseVersion: 0,
  lastEvent: null,
  lastWarehouseEvent: null,
  reconnect: () => {},
});

let singletonConnection: HubConnection | null = null;
let singletonToken: string | null = null;

/**
 * Returns the active SignalR connection ID (if connected) so self-service
 * security changes can invalidate other tabs/devices while keeping this tab alive.
 */
export function getZiloxRealtimeConnectionId(): string | null {
  return singletonConnection?.connectionId ?? null;
}

/**
 * Stops and disposes the active SignalR hub connection.
 * Called on logout, session expiry, and account/tenant switch.
 */
export async function disposeZiloxRealtimeConnection(): Promise<void> {
  const conn = singletonConnection;
  singletonConnection = null;
  singletonToken = null;
  if (!conn) return;
  try {
    if (conn.state !== HubConnectionState.Disconnected) {
      await conn.stop();
    }
  } catch (err) {
    console.warn('[SignalR] Error while stopping connection:', err);
  }
}

export const ZiloxRealtimeProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [authToken, setAuthToken] = useState<string | null>(() => getStoredJwtToken());
  const [status, setStatus] = useState<RealtimeConnectionStatus>('disconnected');
  const [inventoryVersion, setInventoryVersion] = useState(0);
  const [financeVersion, setFinanceVersion] = useState(0);
  const [loyaltyVersion, setLoyaltyVersion] = useState(0);
  const [entitlementsVersion, setEntitlementsVersion] = useState(0);
  const [warehouseVersion, setWarehouseVersion] = useState(0);
  const [lastEvent, setLastEvent] = useState<ZiloxRealtimeEventPayload | null>(null);
  const [lastWarehouseEvent, setLastWarehouseEvent] = useState<ZiloxRealtimeEventPayload | null>(null);
  const [reconnectNonce, setReconnectNonce] = useState(0);

  const coalescedTimersRef = useRef<Record<string, ReturnType<typeof setTimeout>>>({});

  const syncAuthTokenFromStorage = useCallback(() => {
    const nextToken = getStoredJwtToken();
    setAuthToken(prev => (prev === nextToken ? prev : nextToken));
  }, []);

  useEffect(() => {
    if (typeof window === 'undefined') return;
    window.addEventListener('storage', syncAuthTokenFromStorage);
    window.addEventListener('zilox_auth_changed', syncAuthTokenFromStorage);
    window.addEventListener('zilox_query_invalidate', syncAuthTokenFromStorage);
    window.addEventListener('zilox_require_relogin', syncAuthTokenFromStorage);
    return () => {
      window.removeEventListener('storage', syncAuthTokenFromStorage);
      window.removeEventListener('zilox_auth_changed', syncAuthTokenFromStorage);
      window.removeEventListener('zilox_query_invalidate', syncAuthTokenFromStorage);
      window.removeEventListener('zilox_require_relogin', syncAuthTokenFromStorage);
    };
  }, [syncAuthTokenFromStorage]);

  const emitDomainInvalidation = useCallback((payload: ZiloxRealtimeEventPayload) => {
    setLastEvent(payload);
    switch (payload.eventType) {
      case 'INVENTORY_UPDATED':
        setInventoryVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_realtime_inventory', { detail: payload }));
        break;
      case 'INVOICE_OR_TREASURY_UPDATED':
        setFinanceVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_realtime_finance', { detail: payload }));
        window.dispatchEvent(new CustomEvent('erp_treasury_updated', { detail: payload }));
        break;
      case 'LOYALTY_UPDATED':
        setLoyaltyVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_realtime_loyalty', { detail: payload }));
        break;
      case 'ENTITLEMENTS_UPDATED':
        setEntitlementsVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_features_updated', { detail: payload }));
        window.dispatchEvent(new CustomEvent('zilox_realtime_entitlements', { detail: payload }));
        break;
      case 'PREP_ORDER_CREATED':
      case 'PREP_ORDER_UPDATED':
      case 'PREP_ORDER_CANCELLED':
      case 'PREP_ORDER_PREPARED':
      case 'PREP_ORDER_HANDED_OVER':
      case 'RETURN_ARRIVED':
        setWarehouseVersion(v => v + 1);
        setLastWarehouseEvent(payload);
        setInventoryVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_realtime_warehouse', { detail: payload }));
        window.dispatchEvent(new CustomEvent('zilox_realtime_inventory', { detail: payload }));
        break;
      case 'EXPIRY_ALERT_TRIGGERED':
        setWarehouseVersion(v => v + 1);
        setLastWarehouseEvent(payload);
        setInventoryVersion(v => v + 1);
        window.dispatchEvent(new CustomEvent('zilox_realtime_expiry', { detail: payload }));
        window.dispatchEvent(new CustomEvent('zilox_realtime_inventory', { detail: payload }));
        break;
      default:
        break;
    }
  }, []);

  const scheduleCoalescedDispatch = useCallback(
    (payload: ZiloxRealtimeEventPayload) => {
      const isWarehouseAlert =
        payload.eventType === 'PREP_ORDER_CREATED' ||
        payload.eventType === 'PREP_ORDER_UPDATED' ||
        payload.eventType === 'PREP_ORDER_CANCELLED' ||
        payload.eventType === 'PREP_ORDER_PREPARED' ||
        payload.eventType === 'PREP_ORDER_HANDED_OVER' ||
        payload.eventType === 'RETURN_ARRIVED' ||
        payload.eventType === 'EXPIRY_ALERT_TRIGGERED';
      if (isWarehouseAlert) {
        emitDomainInvalidation(payload);
        return;
      }
      const key = payload.eventType || 'UNKNOWN';
      const existingTimer = coalescedTimersRef.current[key];
      if (existingTimer) {
        clearTimeout(existingTimer);
      }
      coalescedTimersRef.current[key] = setTimeout(() => {
        delete coalescedTimersRef.current[key];
        emitDomainInvalidation(payload);
      }, 150);
    },
    [emitDomainInvalidation]
  );

  const reconnect = useCallback(() => {
    setReconnectNonce(n => n + 1);
  }, []);

  useEffect(() => {
    let disposed = false;
    const timersSnapshot = coalescedTimersRef.current;

    if (!authToken) {
      void disposeZiloxRealtimeConnection();
      setStatus('disconnected');
      return () => {
        disposed = true;
      };
    }

    const startConnection = async () => {
      if (singletonConnection && singletonToken !== authToken) {
        await disposeZiloxRealtimeConnection();
      }
      if (disposed) return;

      const currentToken = getStoredJwtToken();
      if (!currentToken) {
        setStatus('disconnected');
        return;
      }

      setStatus('connecting');
      const connection = new HubConnectionBuilder()
        .withUrl('/hubs/zilox', {
          accessTokenFactory: () => getStoredJwtToken() || currentToken,
          transport:
            HttpTransportType.WebSockets |
            HttpTransportType.ServerSentEvents |
            HttpTransportType.LongPolling,
          withCredentials: true,
        })
        .withAutomaticReconnect([0, 1500, 4000, 10000, 20000, 30000])
        .configureLogging(LogLevel.Warning)
        .build();

      connection.on('ZiloxRealtimeEvent', (payload: ZiloxRealtimeEventPayload) => {
        if (disposed || !payload?.eventType) return;
        if (payload.eventType === 'FORCE_LOGOUT') {
          void disposeZiloxRealtimeConnection();
          performImmediateLockout(payload.entityId || 'ERR_ACCOUNT_DISABLED');
          return;
        }
        scheduleCoalescedDispatch(payload);
      });

      connection.onreconnecting(() => {
        if (!disposed) setStatus('reconnecting');
      });

      connection.onreconnected(() => {
        if (disposed) return;
        setStatus('connected');
        const nowIso = new Date().toISOString();
        emitDomainInvalidation({ eventType: 'INVENTORY_UPDATED', timestamp: nowIso });
        emitDomainInvalidation({ eventType: 'INVOICE_OR_TREASURY_UPDATED', timestamp: nowIso });
        emitDomainInvalidation({ eventType: 'LOYALTY_UPDATED', timestamp: nowIso });
        emitDomainInvalidation({ eventType: 'ENTITLEMENTS_UPDATED', timestamp: nowIso });
      });

      connection.onclose(() => {
        if (!disposed) setStatus('disconnected');
      });

      singletonConnection = connection;
      singletonToken = currentToken;

      try {
        await connection.start();
        if (!disposed) {
          setStatus('connected');
        } else {
          await connection.stop();
        }
      } catch (err) {
        if (!disposed) {
          setStatus('disconnected');
          console.warn('[SignalR] Failed to start /hubs/zilox connection:', err);
        }
      }
    };

    void startConnection();

    return () => {
      disposed = true;
      Object.values(timersSnapshot).forEach(t => clearTimeout(t));
      Object.keys(timersSnapshot).forEach(k => delete timersSnapshot[k]);
      void disposeZiloxRealtimeConnection();
    };
  }, [authToken, reconnectNonce, scheduleCoalescedDispatch, emitDomainInvalidation]);

  return (
    <ZiloxRealtimeContext.Provider
      value={{
        status,
        inventoryVersion,
        financeVersion,
        loyaltyVersion,
        entitlementsVersion,
        warehouseVersion,
        lastEvent,
        lastWarehouseEvent,
        reconnect,
      }}
    >
      {children}
    </ZiloxRealtimeContext.Provider>
  );
};

export function useZiloxRealtime(): ZiloxRealtimeContextValue {
  return useContext(ZiloxRealtimeContext);
}
