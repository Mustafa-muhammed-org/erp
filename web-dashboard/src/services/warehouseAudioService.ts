export type WarehouseAudioAlertType =
  | 'PREP_ORDER_CREATED'
  | 'PREP_ORDER_UPDATED'
  | 'PREP_ORDER_CANCELLED'
  | 'RETURN_ARRIVED'
  | 'EXPIRY_CRITICAL_WARNING';

interface ToneStep {
  freq: number;
  startOffsetSec: number;
  durationSec: number;
  gain: number;
  type: OscillatorType;
}

const STORAGE_PREFIX = 'zilox_warehouse_audio_enabled_';

let sharedAudioCtx: AudioContext | null = null;
let listenersAttached = false;

function resolveAudioContextCtor(): typeof AudioContext | null {
  if (typeof window === 'undefined') return null;
  const win = window as unknown as {
    AudioContext?: typeof AudioContext;
    webkitAudioContext?: typeof AudioContext;
  };
  return win.AudioContext || win.webkitAudioContext || null;
}

function getOrCreateAudioContext(): AudioContext | null {
  const Ctor = resolveAudioContextCtor();
  if (!Ctor) return null;
  if (!sharedAudioCtx) {
    sharedAudioCtx = new Ctor();
  }
  return sharedAudioCtx;
}

export function isWarehouseSoundEnabled(userId?: string | null): boolean {
  if (typeof window === 'undefined') return true;
  const key = `${STORAGE_PREFIX}${userId || 'default'}`;
  const stored = window.localStorage.getItem(key);
  return stored === null ? true : stored === 'true';
}

export function setWarehouseSoundEnabled(enabled: boolean, userId?: string | null): void {
  if (typeof window === 'undefined') return;
  const key = `${STORAGE_PREFIX}${userId || 'default'}`;
  window.localStorage.setItem(key, enabled ? 'true' : 'false');
}

export async function unlockWarehouseAudio(): Promise<boolean> {
  const ctx = getOrCreateAudioContext();
  if (!ctx) return false;
  if (ctx.state === 'suspended') {
    await ctx.resume();
  }
  return ctx.state === 'running';
}

export function getWarehouseAudioUnlockState(): 'running' | 'suspended' | 'unavailable' {
  const ctx = getOrCreateAudioContext();
  if (!ctx) return 'unavailable';
  return ctx.state === 'running' ? 'running' : 'suspended';
}

export function registerWarehouseAudioUnlockListeners(onUnlocked?: () => void): () => void {
  if (typeof window === 'undefined') return () => {};
  const handleGesture = () => {
    void unlockWarehouseAudio().then((ok) => {
      if (ok) {
        onUnlocked?.();
      }
    }).catch(() => {
      // Ignore browser autoplay gesture rejection until next interaction
    });
  };

  if (!listenersAttached) {
    listenersAttached = true;
  }
  window.addEventListener('pointerdown', handleGesture, { passive: true, once: true });
  window.addEventListener('keydown', handleGesture, { passive: true, once: true });
  window.addEventListener('touchstart', handleGesture, { passive: true, once: true });

  return () => {
    window.removeEventListener('pointerdown', handleGesture);
    window.removeEventListener('keydown', handleGesture);
    window.removeEventListener('touchstart', handleGesture);
  };
}

function getPatternForAlert(alertType: WarehouseAudioAlertType): ToneStep[] {
  switch (alertType) {
    case 'PREP_ORDER_CREATED':
      // Bright rising triad chime: clear new-order notification
      return [
        { freq: 523.25, startOffsetSec: 0.0, durationSec: 0.14, gain: 0.22, type: 'triangle' },
        { freq: 659.25, startOffsetSec: 0.12, durationSec: 0.14, gain: 0.24, type: 'triangle' },
        { freq: 783.99, startOffsetSec: 0.24, durationSec: 0.16, gain: 0.26, type: 'triangle' },
        { freq: 1046.5, startOffsetSec: 0.38, durationSec: 0.34, gain: 0.28, type: 'sine' },
      ];

    case 'PREP_ORDER_CANCELLED':
      // Urgent alternating descending alert: immediately stop packing
      return [
        { freq: 880.0, startOffsetSec: 0.0, durationSec: 0.16, gain: 0.24, type: 'sawtooth' },
        { freq: 587.33, startOffsetSec: 0.17, durationSec: 0.18, gain: 0.24, type: 'sawtooth' },
        { freq: 880.0, startOffsetSec: 0.38, durationSec: 0.16, gain: 0.24, type: 'sawtooth' },
        { freq: 440.0, startOffsetSec: 0.56, durationSec: 0.36, gain: 0.26, type: 'sawtooth' },
      ];

    case 'PREP_ORDER_UPDATED':
      // Distinct attentive double-ping for edited quantities before prep
      return [
        { freq: 659.25, startOffsetSec: 0.0, durationSec: 0.13, gain: 0.20, type: 'sine' },
        { freq: 880.0, startOffsetSec: 0.15, durationSec: 0.22, gain: 0.22, type: 'sine' },
      ];

    case 'RETURN_ARRIVED':
      // Soft resolving double-chime for warehouse return inspection arrival
      return [
        { freq: 783.99, startOffsetSec: 0.0, durationSec: 0.16, gain: 0.18, type: 'sine' },
        { freq: 587.33, startOffsetSec: 0.16, durationSec: 0.16, gain: 0.16, type: 'sine' },
        { freq: 659.25, startOffsetSec: 0.32, durationSec: 0.28, gain: 0.18, type: 'sine' },
      ];

    case 'EXPIRY_CRITICAL_WARNING':
      // Subtle amber reminder chime for POS near-expiry scan
      return [
        { freq: 698.46, startOffsetSec: 0.0, durationSec: 0.11, gain: 0.15, type: 'sine' },
        { freq: 523.25, startOffsetSec: 0.12, durationSec: 0.16, gain: 0.16, type: 'sine' },
      ];
  }
}

export async function playWarehouseAlertSound(
  alertType: WarehouseAudioAlertType,
  options?: { force?: boolean; userId?: string | null }
): Promise<boolean> {
  if (!options?.force && !isWarehouseSoundEnabled(options?.userId)) {
    return false;
  }

  const ctx = getOrCreateAudioContext();
  if (!ctx) return false;

  try {
    if (ctx.state === 'suspended') {
      await ctx.resume();
    }
    if (ctx.state !== 'running') {
      return false;
    }

    const baseTime = ctx.currentTime + 0.02;
    const steps = getPatternForAlert(alertType);

    for (const step of steps) {
      const osc = ctx.createOscillator();
      const gainNode = ctx.createGain();
      osc.type = step.type;
      osc.frequency.setValueAtTime(step.freq, baseTime + step.startOffsetSec);

      const start = baseTime + step.startOffsetSec;
      const end = start + step.durationSec;

      gainNode.gain.setValueAtTime(0.0001, start);
      gainNode.gain.exponentialRampToValueAtTime(step.gain, start + 0.018);
      gainNode.gain.exponentialRampToValueAtTime(0.0001, end);

      osc.connect(gainNode);
      gainNode.connect(ctx.destination);
      osc.start(start);
      osc.stop(end + 0.02);
    }

    return true;
  } catch {
    return false;
  }
}
