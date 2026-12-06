import { useEffect, useSyncExternalStore } from 'react';
import { fetchCurrentShiftStatus } from './shiftService';
import type { ActiveShiftStatusDto, ServerShiftRecordDto } from '../types/shifts';

/**
 * The one source of the current cashier shift for every screen: GET /api/pos/shifts/current.
 *
 * There is no local copy. While the request is in flight the state is 'loading'; when it fails the
 * state is 'error' and holds no shift, so screens that need a drawer block and show the error
 * instead of working from stale or invented data.
 */
export type ActiveShiftState =
  | { status: 'loading'; data: null; error: null }
  | { status: 'ready'; data: ActiveShiftStatusDto; error: null }
  | { status: 'error'; data: null; error: unknown };

let state: ActiveShiftState = { status: 'loading', data: null, error: null };
let inFlight: Promise<ActiveShiftState> | null = null;
let generation = 0;
let loadedOnce = false;
const listeners = new Set<() => void>();

function setState(next: ActiveShiftState) {
  state = next;
  listeners.forEach(listener => listener());
}

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

function getSnapshot(): ActiveShiftState {
  return state;
}

/**
 * Reloads the shift from the server. Call it after anything that opens, closes or changes the shift
 * (open, close, sale, expense). Concurrent callers share one request.
 */
export function refreshActiveShift(): Promise<ActiveShiftState> {
  if (inFlight) return inFlight;
  if (state.status !== 'ready') {
    setState({ status: 'loading', data: null, error: null });
  }
  return startRequest();
}

/**
 * Drops the current shift at once and loads it again: used when the tenant or the branch changes,
 * so the previous branch's shift is never shown or used while the new one is loading.
 */
export function resetActiveShift(): Promise<ActiveShiftState> {
  // A request still in flight was sent for the previous branch or tenant: its answer is ignored.
  generation += 1;
  inFlight = null;
  setState({ status: 'loading', data: null, error: null });
  return startRequest();
}

function startRequest(): Promise<ActiveShiftState> {
  const requestGeneration = generation;
  const request: Promise<ActiveShiftState> = fetchCurrentShiftStatus()
    .then(data => {
      if (requestGeneration !== generation) return state;
      const next: ActiveShiftState = { status: 'ready', data, error: null };
      setState(next);
      return next;
    }, (error: unknown) => {
      if (requestGeneration !== generation) return state;
      const next: ActiveShiftState = { status: 'error', data: null, error };
      setState(next);
      return next;
    })
    .finally(() => {
      if (inFlight === request) inFlight = null;
      if (requestGeneration === generation) loadedOnce = true;
    });
  inFlight = request;
  return request;
}

// The shift belongs to the signed-in tenant and the active branch: reload it when either changes,
// and when the window regains focus (another terminal or the scheduler may have opened or closed it).
if (typeof window !== 'undefined') {
  const reloadIfUsed = (event: Event) => {
    if (listeners.size > 0) {
      void (event.type === 'focus' ? refreshActiveShift() : resetActiveShift());
    } else {
      // No screen is showing it now: the next screen that needs it loads it fresh.
      loadedOnce = false;
    }
  };
  window.addEventListener('zilox_branch_changed', reloadIfUsed);
  window.addEventListener('zilox_auth_changed', reloadIfUsed);
  window.addEventListener('focus', reloadIfUsed);
}

/** The open shift, or null when the server has none open, is loading, or could not be reached. */
export function getActiveShiftSnapshot(): ServerShiftRecordDto | null {
  return state.status === 'ready' ? state.data.activeShift : null;
}

/** Subscribes the component to the server's current shift and loads it on first use. */
export function useActiveShift(): ActiveShiftState & {
  activeShift: ServerShiftRecordDto | null;
  refresh: () => Promise<ActiveShiftState>;
} {
  const current = useSyncExternalStore(subscribe, getSnapshot, getSnapshot);

  useEffect(() => {
    if (!loadedOnce && !inFlight) {
      void refreshActiveShift();
    }
  }, []);

  return {
    ...current,
    activeShift: current.status === 'ready' ? current.data.activeShift : null,
    refresh: refreshActiveShift
  };
}
