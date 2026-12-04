import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  HttpTransportType,
  LogLevel,
} from '@microsoft/signalr';
import {
  AlertTriangle,
  ArrowDownRight,
  ArrowUpRight,
  Award,
  Bell,
  BellRing,
  CheckCircle2,
  Gift,
  KeyRound,
  Languages,
  LogOut,
  Moon,
  Phone,
  Share,
  Smartphone,
  Sparkles,
  Store,
  Sun,
  Ticket,
  UserPlus,
  X
} from '@/components/shared/icons';
import QrCodeSvg from '../QrCodeSvg';
import BarcodeSvg from '../BarcodeSvg';
import { ModalBackdropPortal } from '../ui/dialog';
import { getTranslation } from '../../lib/i18n';
import { formatLatinDate, formatLatinNumber } from '../../lib/formatters';
import { useSettings } from '../../context/settings-context';
import {
  PublicLoyaltyCardData,
  PublicLoyaltyReward,
  PublicLoyaltyVoucher,
  cancelPublicVoucher,
  fetchPublicLoyaltyCard,
  redeemPublicReward
} from '../../services/loyaltyRewardsService';

interface PublicLoyaltyPortalInfo {
  publicSlug: string;
  storeName: string;
  appDisplayName: string;
  logoUrl?: string | null;
  brandColorHex: string;
  isEnabled: boolean;
  isRewardsCatalogEnabled?: boolean;
  welcomeBonusPoints: number;
  minRedeemablePoints: number;
  pointsRedemptionUnit: number;
  currencyValuePerUnit: number;
  rewards: PublicLoyaltyReward[];
}

interface PublicStoreLoyaltyPortalProps {
  slug: string;
}

function toWesternDigits(input: string): string {
  return input
    .replace(/[\u0660-\u0669]/g, (c) => String(c.charCodeAt(0) - 0x0660))
    .replace(/[\u06F0-\u06F9]/g, (c) => String(c.charCodeAt(0) - 0x06F0));
}

export default function PublicStoreLoyaltyPortal({ slug }: PublicStoreLoyaltyPortalProps) {
  const { effectiveLanguage, setLocale, effectiveTheme, setTheme } = useSettings();
  const lang: 'ar' | 'en' = effectiveLanguage === 'ar' ? 'ar' : 'en';
  const isAr = lang === 'ar';

  const dwTr = (key: string) => getTranslation(lang, `ui.digitalWallet.${key}`);
  const wlTr = (key: string) => getTranslation(lang, `ui.loyalty.whiteLabel.${key}`);
  const ptsUnit = getTranslation(lang, 'ui.loyalty.pointsUnit');

  const [portal, setPortal] = useState<PublicLoyaltyPortalInfo | null>(null);
  const [portalLoading, setPortalLoading] = useState(true);
  const [portalError, setPortalError] = useState<string | null>(null);

  const [phoneInput, setPhoneInput] = useState('');
  const [nameInput, setNameInput] = useState('');
  const [authStep, setAuthStep] = useState<'phone' | 'pin' | 'register'>('phone');
  const [customerExists, setCustomerExists] = useState(false);
  const [customerFirstName, setCustomerFirstName] = useState<string | null>(null);
  const [pinDigits, setPinDigits] = useState<string[]>(['', '', '', '']);
  const pinInputRefs = useRef<(HTMLInputElement | null)[]>([]);
  const [isJoining, setIsJoining] = useState(false);
  const [joinError, setJoinError] = useState<string | null>(null);

  const [card, setCard] = useState<PublicLoyaltyCardData | null>(null);
  const [currencyEquivalent, setCurrencyEquivalent] = useState<number>(0);
  const [welcomeGrantedBanner, setWelcomeGrantedBanner] = useState<number>(0);

  const [actionToast, setActionToast] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [redeemTarget, setRedeemTarget] = useState<PublicLoyaltyReward | null>(null);
  const [cancelTarget, setCancelTarget] = useState<PublicLoyaltyVoucher | null>(null);
  const [isProcessing, setIsProcessing] = useState(false);

  const [installPromptEvent, setInstallPromptEvent] = useState<any>(null);
  const [showIosGuide, setShowIosGuide] = useState(false);
  const [isStandalone, setIsStandalone] = useState(false);

  const [notifications, setNotifications] = useState<Array<{ id: string; title: string; body: string; isRead: boolean; createdAt: string }>>([]);
  const [isBellDrawerOpen, setIsBellDrawerOpen] = useState(false);
  const [pushSubscribed, setPushSubscribed] = useState<boolean>(() => {
    if (typeof window === 'undefined') return false;
    return typeof Notification !== 'undefined' && Notification.permission === 'granted' && localStorage.getItem(`wl_push_sub_${slug.toLowerCase()}`) === '1';
  });
  const [showIosPushGuide, setShowIosPushGuide] = useState(false);
  const [isSubscribingPush, setIsSubscribingPush] = useState(false);
  const [brokenRewardImages, setBrokenRewardImages] = useState<Record<string, boolean>>({});

  const isIosSafari = typeof window !== 'undefined' && /iP(hone|ad|od)/i.test(window.navigator.userAgent);

  const storageKey = `wl_loyalty_session_${slug.toLowerCase()}`;
  const brandColor = portal?.brandColorHex || '#2563EB';
  const appTitle = portal?.appDisplayName || portal?.storeName || '';

  // Detect standalone PWA mode & Android beforeinstallprompt
  useEffect(() => {
    if (typeof window === 'undefined') return;
    const standalone =
      window.matchMedia?.('(display-mode: standalone)')?.matches ||
      (window.navigator as any)?.standalone === true;
    setIsStandalone(Boolean(standalone));

    const handler = (e: Event) => {
      e.preventDefault();
      setInstallPromptEvent(e);
    };
    window.addEventListener('beforeinstallprompt', handler);
    return () => window.removeEventListener('beforeinstallprompt', handler);
  }, []);

  // Load store white-label portal info
  useEffect(() => {
    let active = true;
    setPortalLoading(true);
    setPortalError(null);

    fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/portal`)
      .then(async (res) => {
        const json = await res.json().catch(() => null);
        if (!res.ok || !json?.success) {
          throw new Error(json?.errorCode || 'ERR_LOYALTY_PORTAL_NOT_FOUND');
        }
        return json.data as PublicLoyaltyPortalInfo;
      })
      .then((data) => {
        if (!active) return;
        setPortal(data);
      })
      .catch((err: any) => {
        if (!active) return;
        setPortalError(err?.message || 'ERR_LOYALTY_PORTAL_NOT_FOUND');
      })
      .finally(() => {
        if (active) setPortalLoading(false);
      });

    return () => {
      active = false;
    };
  }, [slug]);

  // Real-time SignalR sync on /hubs/loyalty-public (store updates + signed-in customer points/vouchers)
  const portalHubRef = useRef<HubConnection | null>(null);
  const activeCardToken = card?.loyaltyCardToken || (typeof window !== 'undefined' ? localStorage.getItem(storageKey) : null) || '';

  useEffect(() => {
    if (!slug) return;
    let disposed = false;
    let debounceTimer: ReturnType<typeof setTimeout> | null = null;

    const refreshLivePortalAndCard = () => {
      fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/portal`)
        .then(async (res) => {
          const json = await res.json().catch(() => null);
          if (!res.ok || !json?.success) return null;
          return json.data as PublicLoyaltyPortalInfo;
        })
        .then((latestPortal) => {
          if (disposed || !latestPortal) return;
          setPortal(latestPortal);
          const tokenToLoad = (typeof window !== 'undefined' ? localStorage.getItem(storageKey) : null) || activeCardToken;
          if (tokenToLoad) {
            fetchPublicLoyaltyCard(tokenToLoad)
              .then((latestCard) => {
                if (disposed) return;
                setCard(latestCard);
                if (latestPortal.pointsRedemptionUnit > 0) {
                  setCurrencyEquivalent(
                    Math.round((latestCard.loyaltyPointsBalance / latestPortal.pointsRedemptionUnit) * latestPortal.currencyValuePerUnit)
                  );
                }
              })
              .catch(() => {
                if (typeof window !== 'undefined') localStorage.removeItem(storageKey);
              });
          }
        })
        .catch(() => { /* keep visible portal snapshot until next event */ });
    };

    const query = `slug=${encodeURIComponent(slug)}${activeCardToken ? `&token=${encodeURIComponent(activeCardToken)}` : ''}`;
    const conn = new HubConnectionBuilder()
      .withUrl(`/hubs/loyalty-public?${query}`, {
        transport:
          HttpTransportType.WebSockets |
          HttpTransportType.ServerSentEvents |
          HttpTransportType.LongPolling,
      })
      .withAutomaticReconnect([0, 2000, 5000, 15000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    portalHubRef.current = conn;

    conn.on('LoyaltyRealtimeEvent', () => {
      if (disposed) return;
      if (debounceTimer) clearTimeout(debounceTimer);
      debounceTimer = setTimeout(() => {
        refreshLivePortalAndCard();
      }, 150);
    });

    conn.onreconnected(() => {
      if (disposed) return;
      const latestTok = (typeof window !== 'undefined' ? localStorage.getItem(storageKey) : null) || activeCardToken;
      void conn.invoke('JoinStorePortal', slug, latestTok || null).catch(() => {});
      refreshLivePortalAndCard();
    });

    void conn.start().catch((err) => {
      if (!disposed) console.warn('[LoyaltyPublicHub] Connection warning:', err);
    });

    return () => {
      disposed = true;
      if (debounceTimer) clearTimeout(debounceTimer);
      portalHubRef.current = null;
      if (conn.state !== HubConnectionState.Disconnected) {
        void conn.stop().catch(() => {});
      }
    };
  }, [slug, storageKey]);

  useEffect(() => {
    const conn = portalHubRef.current;
    if (!conn || conn.state !== HubConnectionState.Connected || !activeCardToken) return;
    void conn.invoke('JoinStorePortal', slug, activeCardToken).catch(() => {});
  }, [slug, activeCardToken]);

  // Restore saved member session token for this store if present
  useEffect(() => {
    if (!portal || typeof window === 'undefined') return;
    const savedToken = localStorage.getItem(storageKey);
    if (!savedToken) return;
    fetchPublicLoyaltyCard(savedToken)
      .then((c) => {
        setCard(c);
        if (portal.pointsRedemptionUnit > 0) {
          setCurrencyEquivalent(
            Math.round((c.loyaltyPointsBalance / portal.pointsRedemptionUnit) * portal.currencyValuePerUnit)
          );
        }
      })
      .catch(() => {
        localStorage.removeItem(storageKey);
      });
  }, [portal, storageKey]);

  // Dynamically inject store-only PWA meta tags on client
  useEffect(() => {
    if (!portal || typeof document === 'undefined') return;
    document.title = portal.appDisplayName || portal.storeName;

    const ensureTag = (selector: string, create: () => HTMLElement) => {
      let el = document.querySelector(selector) as HTMLElement | null;
      if (!el) {
        el = create();
        document.head.appendChild(el);
      }
      return el;
    };

    const encodedSlug = encodeURIComponent(portal.publicSlug || slug);
    const manifestLink = ensureTag('link[rel="manifest"]', () => {
      const l = document.createElement('link');
      l.setAttribute('rel', 'manifest');
      return l;
    });
    manifestLink.setAttribute('href', `/api/public/loyalty/${encodedSlug}/manifest.webmanifest`);

    const appleIcon = ensureTag('link[rel="apple-touch-icon"]', () => {
      const l = document.createElement('link');
      l.setAttribute('rel', 'apple-touch-icon');
      return l;
    });
    appleIcon.setAttribute('href', `/api/public/loyalty/${encodedSlug}/icon/192?opaque=true`);

    const themeMeta = ensureTag('meta[name="theme-color"]', () => {
      const m = document.createElement('meta');
      m.setAttribute('name', 'theme-color');
      return m;
    });
    themeMeta.setAttribute('content', portal.brandColorHex || '#2563EB');

    const appleTitle = ensureTag('meta[name="apple-mobile-web-app-title"]', () => {
      const m = document.createElement('meta');
      m.setAttribute('name', 'apple-mobile-web-app-title');
      return m;
    });
    appleTitle.setAttribute('content', portal.appDisplayName || portal.storeName);
  }, [portal, slug]);

  const showSuccessToast = (msg: string) => {
    setActionToast(msg);
    setTimeout(() => setActionToast(null), 4000);
  };

  const handleCheckPhone = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanedPhone = toWesternDigits(phoneInput).trim();
    if (!cleanedPhone) return;
    setIsJoining(true);
    setJoinError(null);

    try {
      const res = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/check-phone`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ phone: cleanedPhone })
      });
      const json = await res.json().catch(() => null);
      if (!res.ok || !json?.success) {
        const code = json?.errorCode || 'ERR_INVALID_PHONE_NUMBER';
        setJoinError(getTranslation(lang, `errors.${code}`) || code);
        return;
      }

      const data = json.data as { exists: boolean; hasPin: boolean; customerFirstName?: string };
      setCustomerExists(Boolean(data.exists));
      setCustomerFirstName(data.customerFirstName || null);
      setPinDigits(['', '', '', '']);
      setAuthStep(data.exists && data.hasPin ? 'pin' : 'register');
      setTimeout(() => pinInputRefs.current[0]?.focus(), 50);
    } catch {
      setJoinError(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsJoining(false);
    }
  };

  const handleVerifyOrRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    const pin = toWesternDigits(pinDigits.join('')).trim();
    if (pin.length !== 4) {
      setJoinError(getTranslation(lang, 'errors.ERR_INVALID_PIN_FORMAT'));
      return;
    }

    setIsJoining(true);
    setJoinError(null);
    try {
      const res = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/verify-or-register`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          phone: toWesternDigits(phoneInput).trim(),
          pin,
          name: authStep === 'register' && !customerExists ? nameInput.trim() : undefined
        })
      });
      const json = await res.json().catch(() => null);
      if (!res.ok || !json?.success) {
        const code = json?.errorCode || 'ERR_LOYALTY_PORTAL_JOIN_FAILED';
        let msg = getTranslation(lang, `errors.${code}`) || code;
        if (code === 'ERR_INVALID_LOYALTY_PIN' && typeof json?.metadata?.remainingAttempts === 'number') {
          msg = `${msg} (${dwTr('remainingAttemptsLabel').replace('{count}', formatLatinNumber(json.metadata.remainingAttempts))})`;
        }
        setJoinError(msg);
        return;
      }

      const data = json.data;
      setCard(data.card);
      setCurrencyEquivalent(Number(data.currencyEquivalent) || 0);
      setAuthStep('phone');
      if (data.isNewMember && Number(data.welcomeBonusGranted) > 0) {
        setWelcomeGrantedBanner(Number(data.welcomeBonusGranted));
      }
      const token = data.sessionToken || data.card?.loyaltyCardToken;
      if (token && typeof window !== 'undefined') {
        localStorage.setItem(storageKey, token);
      }
    } catch {
      setJoinError(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsJoining(false);
    }
  };

  const handlePinDigitChange = (index: number, rawValue: string) => {
    const western = toWesternDigits(rawValue).replace(/\D/g, '');
    if (western.length > 1) {
      const next = ['', '', '', ''];
      for (let i = 0; i < 4; i++) next[i] = western[i] || '';
      setPinDigits(next);
      const focusIdx = Math.min(3, western.length - 1);
      pinInputRefs.current[focusIdx]?.focus();
      return;
    }
    const next = [...pinDigits];
    next[index] = western;
    setPinDigits(next);
    if (western && index < 3) {
      pinInputRefs.current[index + 1]?.focus();
    }
  };

  const handlePinKeyDown = (index: number, e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Backspace' && !pinDigits[index] && index > 0) {
      pinInputRefs.current[index - 1]?.focus();
    }
  };

  const handleLogoutMember = () => {
    if (typeof window !== 'undefined') {
      localStorage.removeItem(storageKey);
    }
    setCard(null);
    setWelcomeGrantedBanner(0);
    setPhoneInput('');
    setNameInput('');
    setPinDigits(['', '', '', '']);
    setAuthStep('phone');
    setJoinError(null);
  };

  const handleInstallApp = async () => {
    if (installPromptEvent) {
      installPromptEvent.prompt();
      await installPromptEvent.userChoice.catch(() => {});
      setInstallPromptEvent(null);
    } else {
      setShowIosGuide(prev => !prev);
    }
  };

  const seenStorageKey = `zilox_seen_loyalty_notif_${slug}`;
  const seenNotificationIdsRef = useRef<Set<string>>(
    (() => {
      try {
        const raw = typeof window !== 'undefined' ? localStorage.getItem(seenStorageKey) : null;
        if (raw) {
          const parsed = JSON.parse(raw);
          if (Array.isArray(parsed)) return new Set<string>(parsed.map(String));
        }
      } catch { /* ignore */ }
      return new Set<string>();
    })()
  );

  const refreshNotifications = React.useCallback(async (showPopupForNew = false) => {
    if (!portal) return;
    const qs = card?.loyaltyCardToken ? `?cardToken=${encodeURIComponent(card.loyaltyCardToken)}` : '';
    try {
      const res = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/notifications${qs}`);
      const json = await res.json().catch(() => null);
      if (res.ok && json?.success && Array.isArray(json.data)) {
        const list = json.data as Array<{ id: string; title: string; body: string; isRead: boolean; createdAt: string }>;
        const hadBaseline = seenNotificationIdsRef.current.size > 0;
        const nowMs = Date.now();
        if (showPopupForNew && hadBaseline && typeof Notification !== 'undefined' && Notification.permission === 'granted') {
          for (const n of list) {
            if (n.body === 'TEST_LOYALTY_NOTIFICATION') continue;
            const ageMs = nowMs - new Date(n.createdAt).getTime();
            if (!seenNotificationIdsRef.current.has(n.id) && ageMs >= 0 && ageMs < 120_000) {
              new Notification(n.title, { body: n.body });
            }
          }
        }
        list.forEach(n => seenNotificationIdsRef.current.add(n.id));
        try {
          localStorage.setItem(seenStorageKey, JSON.stringify(Array.from(seenNotificationIdsRef.current).slice(-100)));
        } catch { /* ignore */ }
        setNotifications(list);
      }
    } catch {
      // Ignore transient polling errors
    }
  }, [portal, slug, card?.loyaltyCardToken, seenStorageKey]);

  useEffect(() => {
    if (!portal) return;
    void refreshNotifications(false);
    const timer = window.setInterval(() => {
      void refreshNotifications(true);
    }, 15000);
    return () => window.clearInterval(timer);
  }, [portal, refreshNotifications]);

function arrayBufferToBase64Url(buf: ArrayBuffer | null): string | undefined {
  if (!buf) return undefined;
  const bytes = new Uint8Array(buf);
  let binary = '';
  for (let i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i]);
  return btoa(binary).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
}

function extractPushKeys(sub: PushSubscription): { p256dh?: string; auth?: string } {
  const raw = typeof sub.toJSON === 'function' ? sub.toJSON() : {};
  const p256dh = raw.keys?.p256dh || arrayBufferToBase64Url(typeof sub.getKey === 'function' ? sub.getKey('p256dh') : null);
  const auth = raw.keys?.auth || arrayBufferToBase64Url(typeof sub.getKey === 'function' ? sub.getKey('auth') : null);
  return { p256dh, auth };
}

  // Verify whether a real PushManager subscription exists; auto-upgrade if permission is granted
  useEffect(() => {
    if (!portal || typeof window === 'undefined' || !('serviceWorker' in navigator)) return;
    if (typeof Notification === 'undefined' || Notification.permission !== 'granted') {
      setPushSubscribed(false);
      return;
    }

    let active = true;
    (async () => {
      const reg = await navigator.serviceWorker.register('/sw.js').catch(() => null);
      if (!reg || !('pushManager' in reg)) {
        if (active) setPushSubscribed(false);
        return;
      }
      await navigator.serviceWorker.ready.catch(() => null);
      const sub = await reg.pushManager.getSubscription().catch(() => null);
      if (sub && sub.endpoint.startsWith('https://')) {
        const { p256dh, auth } = extractPushKeys(sub);
        if (p256dh && auth) {
          await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/push-subscribe`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
              endpoint: sub.endpoint,
              p256dh,
              auth,
              cardToken: card?.loyaltyCardToken || undefined
            })
          }).catch(() => {});
          if (active) setPushSubscribed(true);
          return;
        }
        await sub.unsubscribe().catch(() => {});
      }
      localStorage.removeItem(`wl_push_sub_${slug.toLowerCase()}`);
      if (active) setPushSubscribed(false);
    })();

    return () => { active = false; };
  }, [portal, slug, card?.loyaltyCardToken]);

  const handleEnableNotifications = async () => {
    if (isIosSafari && !isStandalone) {
      setShowIosPushGuide(true);
      return;
    }
    if (typeof Notification === 'undefined') {
      setShowIosPushGuide(true);
      return;
    }

    setIsSubscribingPush(true);
    setActionError(null);
    try {
      const permission = await Notification.requestPermission();
      if (permission !== 'granted') {
        setActionError(dwTr('notificationsBlockedHint'));
        return;
      }

      if (!('serviceWorker' in navigator)) {
        setActionError(dwTr('pushNotSupportedHint'));
        return;
      }

      const reg = await navigator.serviceWorker.register('/sw.js');
      await navigator.serviceWorker.ready;
      if (!('pushManager' in reg)) {
        setActionError(dwTr('pushNotSupportedHint'));
        return;
      }

      let activeSub = await reg.pushManager.getSubscription();
      if (activeSub) {
        const checkKeys = extractPushKeys(activeSub);
        if (!checkKeys.p256dh || !checkKeys.auth || !activeSub.endpoint.startsWith('https://')) {
          await activeSub.unsubscribe().catch(() => {});
          activeSub = null;
        }
      }
      if (!activeSub) {
        const vapidRes = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/vapid-public-key`);
        const vapidJson = vapidRes.ok ? await vapidRes.json().catch(() => null) : null;
        if (!vapidJson?.publicKey) {
          setActionError(dwTr('vapidNotConfiguredHint'));
          return;
        }
        const pad = '='.repeat((4 - (vapidJson.publicKey.length % 4)) % 4);
        const b64 = (vapidJson.publicKey + pad).replace(/-/g, '+').replace(/_/g, '/');
        const rawKey = Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));
        activeSub = await reg.pushManager.subscribe({
          userVisibleOnly: true,
          applicationServerKey: rawKey
        });
      }

      const { p256dh, auth } = extractPushKeys(activeSub);
      const subRes = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/push-subscribe`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          endpoint: activeSub.endpoint,
          p256dh,
          auth,
          cardToken: card?.loyaltyCardToken || undefined
        })
      });
      if (!subRes.ok) {
        setActionError(dwTr('pushSubscribeFailedHint'));
        return;
      }

      if (typeof window !== 'undefined') {
        localStorage.setItem(`wl_push_sub_${slug.toLowerCase()}`, '1');
      }
      setPushSubscribed(true);
      setShowIosPushGuide(false);
      showSuccessToast(dwTr('notificationsEnabledToast'));
    } catch (err: any) {
      setActionError(err?.message || getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    } finally {
      setIsSubscribingPush(false);
    }
  };

  const handleSendTestNotification = async () => {
    try {
      const qs = card?.loyaltyCardToken ? `?cardToken=${encodeURIComponent(card.loyaltyCardToken)}` : '';
      const res = await fetch(`/api/public/loyalty/${encodeURIComponent(slug)}/test-notification${qs}`, {
        method: 'POST'
      });
      const json = await res.json().catch(() => null);
      if (res.ok && json?.success && json.data) {
        setNotifications(prev => [json.data, ...prev]);
        if (typeof Notification !== 'undefined' && Notification.permission === 'granted') {
          new Notification(portal?.storeName || appTitle, {
            body: dwTr('testNotificationBody').replace('{storeName}', portal?.storeName || appTitle)
          });
        }
        showSuccessToast(dwTr('testNotificationSent'));
      }
    } catch {
      setActionError(getTranslation(lang, 'errors.ERR_NETWORK_ERROR'));
    }
  };

  const { availableRewards, upcomingRewards } = useMemo(() => {
    if (!card) return { availableRewards: [], upcomingRewards: [] };
    const bal = card.loyaltyPointsBalance;
    const avail: PublicLoyaltyReward[] = [];
    const upc: PublicLoyaltyReward[] = [];
    for (const r of card.rewards || []) {
      if (bal >= r.pointsCost) avail.push(r);
      else upc.push(r);
    }
    return { availableRewards: avail, upcomingRewards: upc };
  }, [card]);

  const handleConfirmRedeem = async () => {
    if (!redeemTarget || !card) return;
    setIsProcessing(true);
    setActionError(null);
    try {
      await redeemPublicReward(card.loyaltyCardToken, redeemTarget.id);
      const updated = await fetchPublicLoyaltyCard(card.loyaltyCardToken);
      setCard(updated);
      if (portal && portal.pointsRedemptionUnit > 0) {
        setCurrencyEquivalent(
          Math.round((updated.loyaltyPointsBalance / portal.pointsRedemptionUnit) * portal.currencyValuePerUnit)
        );
      }
      setRedeemTarget(null);
      showSuccessToast(dwTr('redeemSuccess'));
    } catch (err: any) {
      const code = err?.message || 'ERR_REWARD_REDEEM_FAILED';
      setActionError(getTranslation(lang, `errors.${code}`) || code);
    } finally {
      setIsProcessing(false);
    }
  };

  const handleConfirmCancelVoucher = async () => {
    if (!cancelTarget || !card) return;
    setIsProcessing(true);
    setActionError(null);
    try {
      const updated = await cancelPublicVoucher(card.loyaltyCardToken, cancelTarget.id);
      setCard(updated);
      if (portal && portal.pointsRedemptionUnit > 0) {
        setCurrencyEquivalent(
          Math.round((updated.loyaltyPointsBalance / portal.pointsRedemptionUnit) * portal.currencyValuePerUnit)
        );
      }
      setCancelTarget(null);
      showSuccessToast(dwTr('cancelSuccess'));
    } catch (err: any) {
      const code = err?.message || 'ERR_VOUCHER_CANCEL_FAILED';
      setActionError(getTranslation(lang, `errors.${code}`) || code);
    } finally {
      setIsProcessing(false);
    }
  };

  if (portalLoading) {
    return (
      <div dir={isAr ? 'rtl' : 'ltr'} className="min-h-screen bg-background flex items-center justify-center p-6">
        <div className="flex flex-col items-center gap-3 text-muted-foreground">
          <div className="w-10 h-10 rounded-full border-2 border-primary border-t-transparent animate-spin" />
          <p className="text-sm font-medium">{dwTr('loading')}</p>
        </div>
      </div>
    );
  }

  if (portalError || !portal) {
    return (
      <div dir={isAr ? 'rtl' : 'ltr'} className="min-h-screen bg-background flex items-center justify-center p-6">
        <div className="max-w-sm w-full rounded-2xl border border-border bg-card p-6 text-center space-y-3 shadow-sm">
          <AlertTriangle className="w-10 h-10 text-amber-500 mx-auto" />
          <h1 className="text-base font-bold text-foreground">{dwTr('notFoundTitle')}</h1>
          <p className="text-xs text-muted-foreground">{dwTr('notFoundDesc')}</p>
        </div>
      </div>
    );
  }

  const iconSrc = portal.logoUrl || `/api/public/loyalty/${encodeURIComponent(portal.publicSlug)}/icon/192`;

  return (
    <div dir={isAr ? 'rtl' : 'ltr'} className="min-h-screen bg-muted/30 text-foreground pb-12">
      {/* Branded Store Header (Zero ZiloX branding) */}
      <header
        className="sticky top-0 z-30 border-b border-border/60 backdrop-blur-md bg-card/90"
        style={{ borderTopWidth: '3px', borderTopColor: brandColor }}
      >
        <div className="max-w-md mx-auto px-4 h-14 flex items-center justify-between gap-2">
          <div className="flex items-center gap-2.5 min-w-0">
            <img
              src={iconSrc}
              alt={portal.storeName}
              className="w-9 h-9 rounded-xl object-cover border border-border shrink-0"
            />
            <div className="min-w-0">
              <h1 className="text-sm font-bold text-foreground truncate">{portal.storeName}</h1>
              <p className="text-[11px] text-muted-foreground truncate">{wlTr('loyaltyClubSubtitle')}</p>
            </div>
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            {portal.isEnabled && (
            <button
              type="button"
              onClick={() => {
                setIsBellDrawerOpen(true);
                void refreshNotifications(false);
              }}
              className="relative p-2 rounded-lg border border-border bg-background hover:bg-muted text-foreground"
              aria-label={dwTr('notificationsTitle')}
            >
              <Bell className="w-4 h-4" />
              {notifications.filter(n => !n.isRead).length > 0 && (
                <span
                  className="absolute -top-1 -end-1 min-w-[16px] h-4 px-1 rounded-full text-[10px] font-bold text-white flex items-center justify-center font-mono"
                  style={{ backgroundColor: brandColor }}
                >
                  {formatLatinNumber(notifications.filter(n => !n.isRead).length)}
                </span>
              )}
            </button>
            )}
            <button
              type="button"
              onClick={() => setLocale(isAr ? 'en' : 'ar')}
              className="p-2 rounded-lg border border-border bg-background hover:bg-muted text-xs font-medium"
              aria-label="Language"
            >
              <Languages className="w-4 h-4" />
            </button>
            <button
              type="button"
              onClick={() => setTheme(effectiveTheme === 'dark' ? 'light' : 'dark')}
              className="p-2 rounded-lg border border-border bg-background hover:bg-muted"
              aria-label="Theme"
            >
              {effectiveTheme === 'dark' ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
            </button>
            {card && (
              <button
                type="button"
                onClick={handleLogoutMember}
                className="p-2 rounded-lg border border-border bg-background hover:bg-muted text-muted-foreground"
                title={wlTr('switchAccount')}
              >
                <LogOut className="w-4 h-4" />
              </button>
            )}
          </div>
        </div>
      </header>

      <main className="max-w-md mx-auto px-4 pt-4 space-y-4">
        {/* 1-Tap Add to Home Screen Banner */}
        {portal.isEnabled && !isStandalone && (
          <div
            className="rounded-2xl border p-3.5 bg-card shadow-sm space-y-2.5"
            style={{ borderColor: `${brandColor}40` }}
          >
            <div className="flex items-center justify-between gap-3">
              <div className="flex items-center gap-2.5 min-w-0">
                <div
                  className="w-9 h-9 rounded-xl flex items-center justify-center text-white shrink-0"
                  style={{ backgroundColor: brandColor }}
                >
                  <Smartphone className="w-4 h-4" />
                </div>
                <div className="min-w-0">
                  <p className="text-xs font-bold text-foreground truncate">
                    {dwTr('installStoreApp').replace('{storeName}', portal.storeName)}
                  </p>
                  <p className="text-[11px] text-muted-foreground truncate">
                    {wlTr('installAppDesc')}
                  </p>
                </div>
              </div>
              <button
                type="button"
                onClick={handleInstallApp}
                className="px-3 py-1.5 rounded-xl text-xs font-bold text-white shrink-0 shadow-sm"
                style={{ backgroundColor: brandColor }}
              >
                {wlTr('installButton')}
              </button>
            </div>

            {showIosGuide && (
              <div className="rounded-xl bg-muted/60 p-2.5 text-[11px] text-foreground space-y-1 border border-border">
                <div className="flex items-center justify-between">
                  <span className="font-bold flex items-center gap-1">
                    <Share className="w-3.5 h-3.5" style={{ color: brandColor }} />
                    {wlTr('iosGuideTitle')}
                  </span>
                  <button type="button" onClick={() => setShowIosGuide(false)}>
                    <X className="w-3.5 h-3.5 text-muted-foreground" />
                  </button>
                </div>
                <p className="text-muted-foreground m-0">{wlTr('iosGuideSteps')}</p>
              </div>
            )}
          </div>
        )}

        {/* Prominent Notification Opt-In Card */}
        <div className="rounded-2xl border border-border bg-card p-3.5 shadow-sm space-y-2.5">
          {pushSubscribed ? (
            <div className="flex items-center justify-between gap-2 flex-wrap">
              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full bg-emerald-500/15 text-emerald-700 dark:text-emerald-300 text-xs font-bold">
                <CheckCircle2 className="w-3.5 h-3.5" />
                <span>{dwTr('notificationsEnabledPill')}</span>
              </span>
              <button
                type="button"
                onClick={handleSendTestNotification}
                className="px-3 py-1.5 rounded-xl border border-border bg-background hover:bg-muted text-xs font-semibold"
              >
                {dwTr('sendTestNotificationBtn')}
              </button>
            </div>
          ) : (
            <div className="flex items-center justify-between gap-3">
              <div className="flex items-center gap-2.5 min-w-0">
                <div
                  className="w-9 h-9 rounded-xl flex items-center justify-center text-white shrink-0"
                  style={{ backgroundColor: brandColor }}
                >
                  <BellRing className="w-4 h-4" />
                </div>
                <div className="min-w-0">
                  <p className="text-xs font-bold text-foreground truncate m-0">
                    {dwTr('enableNotificationsBannerTitle')}
                  </p>
                  <p className="text-[11px] text-muted-foreground truncate m-0">
                    {dwTr('enableNotificationsBannerDesc')}
                  </p>
                </div>
              </div>
              <button
                type="button"
                disabled={isSubscribingPush}
                onClick={handleEnableNotifications}
                className="px-3 py-1.5 rounded-xl text-xs font-bold text-white shrink-0 shadow-sm disabled:opacity-60"
                style={{ backgroundColor: brandColor }}
              >
                {dwTr('enableNotificationsBtn')}
              </button>
            </div>
          )}

          {showIosPushGuide && (
            <div className="rounded-xl bg-amber-500/10 border border-amber-500/30 p-3 text-xs text-foreground space-y-1">
              <div className="flex items-center justify-between">
                <span className="font-bold text-amber-700 dark:text-amber-300">{dwTr('iosPushGuideTitle')}</span>
                <button type="button" onClick={() => setShowIosPushGuide(false)}>
                  <X className="w-3.5 h-3.5 text-muted-foreground" />
                </button>
              </div>
              <p className="text-[11px] text-muted-foreground m-0">{dwTr('iosPushGuideBody')}</p>
            </div>
          )}
        </div>

        {actionToast && (
          <div className="rounded-xl bg-emerald-500/10 border border-emerald-500/30 text-emerald-700 dark:text-emerald-300 px-3.5 py-2.5 text-xs font-semibold flex items-center gap-2">
            <CheckCircle2 className="w-4 h-4 shrink-0" />
            <span>{actionToast}</span>
          </div>
        )}

        {actionError && (
          <div className="rounded-xl bg-red-500/10 border border-red-500/30 text-red-700 dark:text-red-300 px-3.5 py-2.5 text-xs font-semibold flex items-center gap-2">
            <AlertTriangle className="w-4 h-4 shrink-0" />
            <span>{actionError}</span>
          </div>
        )}

        {!portal.isEnabled ? (
          <div className="rounded-2xl border border-border bg-card p-7 text-center space-y-3 shadow-sm">
            <img
              src={iconSrc}
              alt={portal.storeName}
              className="w-16 h-16 rounded-2xl object-cover border border-border mx-auto shadow-xs"
            />
            <div
              className="w-10 h-10 rounded-full mx-auto flex items-center justify-center text-white"
              style={{ backgroundColor: brandColor }}
            >
              <Store className="w-5 h-5" />
            </div>
            <h2 className="text-base font-bold text-foreground m-0">
              {dwTr('programPausedTitle')}
            </h2>
            <p className="text-xs text-muted-foreground leading-relaxed m-0">
              {dwTr('programPausedDesc').replace('{storeName}', portal.storeName)}
            </p>
          </div>
        ) : !card ? (
          /* Two-Step Secure Phone + 4-Digit PIN Login / Registration */
          <div className="rounded-2xl border border-border bg-card p-5 shadow-sm space-y-4">
            <div className="text-center space-y-1.5">
              <div
                className="w-12 h-12 rounded-2xl mx-auto flex items-center justify-center text-white shadow-sm"
                style={{ backgroundColor: brandColor }}
              >
                {authStep === 'phone' ? <Award className="w-6 h-6" /> : <KeyRound className="w-6 h-6" />}
              </div>
              <h2 className="text-base font-bold text-foreground">
                {authStep === 'phone'
                  ? wlTr('joinCardTitle')
                  : authStep === 'pin'
                    ? (customerFirstName
                        ? dwTr('welcomeBackName').replace('{name}', customerFirstName)
                        : dwTr('enterPinTitle'))
                    : wlTr('createPinCardTitle')}
              </h2>
              <p className="text-xs text-muted-foreground">
                {authStep === 'phone'
                  ? (portal.welcomeBonusPoints > 0
                      ? wlTr('joinCardSubtitleWithBonus').replace('{points}', formatLatinNumber(portal.welcomeBonusPoints))
                      : wlTr('joinCardSubtitle'))
                  : authStep === 'pin'
                    ? dwTr('enterFourDigitPinPrompt')
                    : dwTr('createFourDigitPinPrompt')}
              </p>
            </div>

            {authStep === 'phone' ? (
              <form onSubmit={handleCheckPhone} className="space-y-3">
                <div>
                  <label className="block text-xs font-semibold text-foreground mb-1">
                    {wlTr('phoneLabel')}
                  </label>
                  <div className="relative">
                    <Phone className="w-4 h-4 text-muted-foreground absolute top-1/2 -translate-y-1/2 start-3" />
                    <input
                      type="tel"
                      dir="ltr"
                      required
                      placeholder="0770 000 0000"
                      value={phoneInput}
                      onChange={(e) => setPhoneInput(toWesternDigits(e.target.value))}
                      className="w-full ps-9 pe-3 py-2.5 rounded-xl border border-border bg-background text-sm font-mono focus:outline-none focus:ring-2"
                      style={{ ['--tw-ring-color' as any]: brandColor }}
                    />
                  </div>
                </div>

                {joinError && (
                  <p className="text-xs font-medium text-red-600 dark:text-red-400 m-0">{joinError}</p>
                )}

                <button
                  type="submit"
                  disabled={isJoining}
                  className="w-full py-2.5 rounded-xl text-sm font-bold text-white shadow-sm disabled:opacity-60 transition-opacity"
                  style={{ backgroundColor: brandColor }}
                >
                  {isJoining ? wlTr('checking') : dwTr('continueBtn')}
                </button>
              </form>
            ) : (
              <form onSubmit={handleVerifyOrRegister} className="space-y-4">
                {authStep === 'register' && !customerExists && (
                  <div>
                    <label className="block text-xs font-semibold text-foreground mb-1">
                      {wlTr('fullNameLabel')}
                    </label>
                    <div className="relative">
                      <UserPlus className="w-4 h-4 text-muted-foreground absolute top-1/2 -translate-y-1/2 start-3" />
                      <input
                        type="text"
                        required
                        placeholder={wlTr('fullNamePlaceholder')}
                        value={nameInput}
                        onChange={(e) => setNameInput(e.target.value)}
                        className="w-full ps-9 pe-3 py-2.5 rounded-xl border border-border bg-background text-sm focus:outline-none focus:ring-2"
                      />
                    </div>
                  </div>
                )}

                <div className="space-y-2">
                  <label className="block text-xs font-semibold text-foreground text-center">
                    {authStep === 'pin' ? dwTr('enterFourDigitPinPrompt') : dwTr('createFourDigitPinPrompt')}
                  </label>
                  <div dir="ltr" className="flex items-center justify-center gap-2.5">
                    {pinDigits.map((digit, idx) => (
                      <input
                        key={idx}
                        ref={(el) => { pinInputRefs.current[idx] = el; }}
                        type="password"
                        inputMode="numeric"
                        maxLength={4}
                        value={digit}
                        onChange={(e) => handlePinDigitChange(idx, e.target.value)}
                        onKeyDown={(e) => handlePinKeyDown(idx, e)}
                        className="w-12 h-13 text-center text-lg font-mono font-bold rounded-xl border border-border bg-background focus:outline-none focus:ring-2"
                        style={{ ['--tw-ring-color' as any]: brandColor }}
                      />
                    ))}
                  </div>
                  {authStep === 'pin' && (
                    <p className="text-[11px] text-muted-foreground text-center m-0 pt-1">
                      {dwTr('forgotPinCashierHint')}
                    </p>
                  )}
                </div>

                {joinError && (
                  <p className="text-xs font-medium text-red-600 dark:text-red-400 text-center m-0">{joinError}</p>
                )}

                <div className="space-y-2">
                  <button
                    type="submit"
                    disabled={isJoining}
                    className="w-full py-2.5 rounded-xl text-sm font-bold text-white shadow-sm disabled:opacity-60 transition-opacity"
                    style={{ backgroundColor: brandColor }}
                  >
                    {isJoining
                      ? wlTr('checking')
                      : authStep === 'pin'
                        ? wlTr('viewMyPointsButton')
                        : wlTr('createMyCardButton')}
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      setAuthStep('phone');
                      setPinDigits(['', '', '', '']);
                      setJoinError(null);
                    }}
                    className="w-full py-2 rounded-xl border border-border text-xs font-semibold text-muted-foreground hover:bg-muted"
                  >
                    {dwTr('changePhoneBtn')}
                  </button>
                </div>
              </form>
            )}
          </div>
        ) : (
          /* Authenticated Customer Digital Card */
          <>
            {welcomeGrantedBanner > 0 && (
              <div
                className="rounded-2xl p-3.5 text-white flex items-center gap-2.5 shadow-sm"
                style={{ backgroundColor: brandColor }}
              >
                <Sparkles className="w-5 h-5 shrink-0" />
                <p className="text-xs font-bold m-0">
                  {wlTr('welcomeBonusBanner').replace('{points}', formatLatinNumber(welcomeGrantedBanner))}
                </p>
              </div>
            )}

            {/* Branded Digital Member Card */}
            <div
              className="rounded-3xl p-5 text-white shadow-lg relative overflow-hidden space-y-4"
              style={{
                background: `linear-gradient(135deg, ${brandColor}, ${brandColor}dd)`
              }}
            >
              <div className="flex items-center justify-between gap-2">
                <div>
                  <p className="text-[11px] uppercase tracking-wider opacity-85 m-0">{portal.storeName}</p>
                  <h2 className="text-lg font-extrabold m-0">{card.customerName}</h2>
                </div>
                <span className="px-2.5 py-1 rounded-full bg-white/20 text-[11px] font-mono font-bold">
                  {card.loyaltyMemberCode}
                </span>
              </div>

              <div className="flex items-end justify-between gap-3 pt-1">
                <div>
                  <p className="text-xs opacity-85 m-0">{dwTr('pointsBalance')}</p>
                  <div className="flex items-baseline gap-1.5">
                    <span className="text-3xl font-black font-mono tabular-nums">
                      {formatLatinNumber(card.loyaltyPointsBalance)}
                    </span>
                    <span className="text-xs font-bold opacity-90">{ptsUnit}</span>
                  </div>
                  <p className="text-xs opacity-90 mt-0.5 font-mono tabular-nums">
                    {wlTr('equalsIqd').replace('{amount}', formatLatinNumber(currencyEquivalent))}
                  </p>
                  {Number((card as any).pendingLoyaltyPointsBalance || 0) > 0 && (
                    <span className="inline-flex items-center gap-1 mt-1.5 px-2.5 py-0.5 rounded-full bg-amber-400/25 border border-amber-200/40 text-amber-50 text-[11px] font-bold tabular-nums">
                      {wlTr('frozenPointsBadge').replace('{points}', formatLatinNumber(Number((card as any).pendingLoyaltyPointsBalance)))}
                    </span>
                  )}
                </div>

                <div className="bg-white p-2 rounded-2xl shadow-sm shrink-0">
                  <QrCodeSvg value={card.loyaltyMemberCode || card.loyaltyCardToken} size={86} />
                </div>
              </div>

              {card.loyaltyMemberCode && (
                <div className="bg-white/95 rounded-xl px-3 py-1.5 flex justify-center">
                  <BarcodeSvg value={card.loyaltyMemberCode} height={32} />
                </div>
              )}
            </div>

            {/* Active Vouchers */}
            {card.activeVouchers?.length > 0 && (
              <section className="rounded-2xl border border-border bg-card p-4 space-y-3">
                <h3 className="text-xs font-bold text-foreground flex items-center gap-1.5 m-0">
                  <Ticket className="w-4 h-4" style={{ color: brandColor }} />
                  <span>{dwTr('activeVouchers')}</span>
                </h3>
                <div className="space-y-2">
                  {card.activeVouchers.map((v) => (
                    <div
                      key={v.id}
                      className="rounded-xl border border-border bg-muted/40 p-3 flex items-center justify-between gap-3"
                    >
                      <div className="min-w-0">
                        <p className="text-xs font-bold text-foreground truncate m-0">{v.rewardTitle}</p>
                        <p className="text-[11px] font-mono text-muted-foreground m-0">{v.voucherCode}</p>
                      </div>
                      <button
                        type="button"
                        onClick={() => setCancelTarget(v)}
                        className="px-2.5 py-1 rounded-lg border border-border text-[11px] font-semibold hover:bg-muted shrink-0"
                      >
                        {dwTr('cancelVoucher')}
                      </button>
                    </div>
                  ))}
                </div>
              </section>
            )}

            {/* Rewards Catalog */}
            {portal.isRewardsCatalogEnabled !== false && card.isRewardsCatalogEnabled !== false && (availableRewards.length > 0 || upcomingRewards.length > 0) && (
              <section className="rounded-2xl border border-border bg-card p-4 space-y-3">
                <h3 className="text-xs font-bold text-foreground flex items-center gap-1.5 m-0">
                  <Gift className="w-4 h-4" style={{ color: brandColor }} />
                  <span>{dwTr('rewardsCatalog')}</span>
                </h3>
                <div className="space-y-2.5">
                  {availableRewards.map((r) => {
                    const showImg = Boolean(r.imageUrl) && !brokenRewardImages[r.id];
                    return (
                      <div
                        key={r.id}
                        className="rounded-xl border border-border p-3 flex items-center justify-between gap-3"
                      >
                        <div className="flex items-center gap-3 min-w-0">
                          {showImg ? (
                            <img
                              src={r.imageUrl!}
                              alt={r.title}
                              onError={() => setBrokenRewardImages(prev => ({ ...prev, [r.id]: true }))}
                              className="w-14 h-14 object-cover rounded-xl border border-border shrink-0"
                            />
                          ) : (
                            <div
                              className="w-14 h-14 rounded-xl border flex items-center justify-center shrink-0"
                              style={{ backgroundColor: `${brandColor}15`, borderColor: `${brandColor}35`, color: brandColor }}
                            >
                              <Gift className="w-6 h-6" />
                            </div>
                          )}
                          <div className="min-w-0">
                            <p className="text-xs font-bold text-foreground truncate m-0">{r.title}</p>
                            <p className="text-[11px] font-mono text-muted-foreground m-0 mt-0.5">
                              {formatLatinNumber(r.pointsCost)} {ptsUnit}
                            </p>
                          </div>
                        </div>
                        <button
                          type="button"
                          disabled={!r.inStock}
                          onClick={() => setRedeemTarget(r)}
                          className="px-3 py-1.5 rounded-xl text-xs font-bold text-white shrink-0 disabled:opacity-40"
                          style={{ backgroundColor: brandColor }}
                        >
                          {r.inStock ? dwTr('redeemNow') : dwTr('outOfStock')}
                        </button>
                      </div>
                    );
                  })}
                  {upcomingRewards.map((r) => {
                    const showImg = Boolean(r.imageUrl) && !brokenRewardImages[r.id];
                    return (
                      <div
                        key={r.id}
                        className="rounded-xl border border-border/60 bg-muted/30 p-3 flex items-center justify-between gap-3 opacity-80"
                      >
                        <div className="flex items-center gap-3 min-w-0">
                          {showImg ? (
                            <img
                              src={r.imageUrl!}
                              alt={r.title}
                              onError={() => setBrokenRewardImages(prev => ({ ...prev, [r.id]: true }))}
                              className="w-14 h-14 object-cover rounded-xl border border-border shrink-0"
                            />
                          ) : (
                            <div
                              className="w-14 h-14 rounded-xl border flex items-center justify-center shrink-0"
                              style={{ backgroundColor: `${brandColor}12`, borderColor: `${brandColor}25`, color: brandColor }}
                            >
                              <Gift className="w-6 h-6" />
                            </div>
                          )}
                          <div className="min-w-0">
                            <p className="text-xs font-semibold text-foreground truncate m-0">{r.title}</p>
                            <p className="text-[11px] font-mono text-muted-foreground m-0 mt-0.5">
                              {formatLatinNumber(r.pointsCost)} {ptsUnit}
                            </p>
                          </div>
                        </div>
                        <span className="text-[11px] font-semibold text-muted-foreground shrink-0">
                          {dwTr('insufficientPoints')}
                        </span>
                      </div>
                    );
                  })}
                </div>
              </section>
            )}

            {/* Recent Points History */}
            <section className="rounded-2xl border border-border bg-card p-4 space-y-3">
              <h3 className="text-xs font-bold text-foreground m-0">{dwTr('recentHistory')}</h3>
              {card.recentTransactions?.length === 0 ? (
                <p className="text-xs text-muted-foreground m-0">{dwTr('noHistory')}</p>
              ) : (
                <div className="divide-y divide-border">
                  {card.recentTransactions.map((tx) => {
                    const isPositive = tx.pointsChange >= 0;
                    return (
                      <div key={tx.id} className="py-2.5 flex items-center justify-between gap-3">
                        <div className="flex items-center gap-2 min-w-0">
                          <span
                            className={`w-7 h-7 rounded-lg flex items-center justify-center shrink-0 ${
                              isPositive ? 'bg-emerald-500/10 text-emerald-600' : 'bg-amber-500/10 text-amber-600'
                            }`}
                          >
                            {isPositive ? <ArrowUpRight className="w-4 h-4" /> : <ArrowDownRight className="w-4 h-4" />}
                          </span>
                          <div className="min-w-0">
                            <p className="text-xs font-semibold text-foreground truncate m-0">
                              {tx.type === 'WelcomeBonus'
                                ? wlTr('txWelcomeBonus')
                                : tx.type === 'Earned'
                                  ? wlTr('txEarned')
                                  : tx.type === 'Redeemed'
                                    ? wlTr('txRedeemed')
                                    : tx.type}
                            </p>
                            <p className="text-[11px] font-mono text-muted-foreground m-0">
                              {formatLatinDate(tx.createdAt, lang)}
                            </p>
                          </div>
                        </div>
                        <span
                          className={`text-xs font-bold font-mono tabular-nums ${
                            isPositive ? 'text-emerald-600' : 'text-amber-600'
                          }`}
                        >
                          {isPositive ? '+' : ''}
                          {formatLatinNumber(tx.pointsChange)}
                        </span>
                      </div>
                    );
                  })}
                </div>
              )}
            </section>
          </>
        )}
      </main>

      {/* Redeem Confirmation Modal */}
      {redeemTarget && card && (
        <ModalBackdropPortal>
          <div className="fixed inset-0 z-50 bg-black/50 flex items-center justify-center p-4">
            <div dir={isAr ? 'rtl' : 'ltr'} className="bg-card border border-border rounded-2xl max-w-sm w-full p-5 space-y-4 shadow-xl">
              <h3 className="text-sm font-bold text-foreground m-0">{dwTr('confirmRedeemTitle')}</h3>
              <div className="flex items-center gap-3 p-3 rounded-xl bg-muted/40 border border-border">
                {redeemTarget.imageUrl && !brokenRewardImages[redeemTarget.id] ? (
                  <img
                    src={redeemTarget.imageUrl}
                    alt={redeemTarget.title}
                    className="w-14 h-14 object-cover rounded-xl border border-border shrink-0"
                  />
                ) : (
                  <div
                    className="w-14 h-14 rounded-xl border flex items-center justify-center shrink-0"
                    style={{ backgroundColor: `${brandColor}15`, borderColor: `${brandColor}35`, color: brandColor }}
                  >
                    <Gift className="w-6 h-6" />
                  </div>
                )}
                <div className="min-w-0">
                  <p className="text-xs font-bold text-foreground m-0 truncate">{redeemTarget.title}</p>
                  <p className="text-xs font-mono font-bold m-0 mt-0.5" style={{ color: brandColor }}>
                    {formatLatinNumber(redeemTarget.pointsCost)} {ptsUnit}
                  </p>
                </div>
              </div>
              <div className="rounded-xl border border-border bg-background p-3 space-y-1.5 text-xs">
                <div className="flex justify-between">
                  <span className="text-muted-foreground">{dwTr('currentBalanceLabel')}</span>
                  <span className="font-mono font-bold">{formatLatinNumber(card.loyaltyPointsBalance)} {ptsUnit}</span>
                </div>
                <div className="flex justify-between">
                  <span className="text-muted-foreground">{dwTr('remainingAfterRedeemLabel')}</span>
                  <span className="font-mono font-bold text-emerald-600">
                    {formatLatinNumber(Math.max(0, card.loyaltyPointsBalance - redeemTarget.pointsCost))} {ptsUnit}
                  </span>
                </div>
              </div>
              <div className="flex justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setRedeemTarget(null)}
                  className="px-3.5 py-2 rounded-xl border border-border text-xs font-semibold"
                >
                  {dwTr('cancel')}
                </button>
                <button
                  type="button"
                  disabled={isProcessing}
                  onClick={handleConfirmRedeem}
                  className="px-4 py-2 rounded-xl text-xs font-bold text-white"
                  style={{ backgroundColor: brandColor }}
                >
                  {dwTr('confirmRedeem')}
                </button>
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Notifications Slide-Over Drawer */}
      {isBellDrawerOpen && (
        <ModalBackdropPortal>
          <div className="fixed inset-0 z-50 bg-black/40 flex justify-end">
            <div dir={isAr ? 'rtl' : 'ltr'} className="bg-card border-s border-border w-full max-w-sm h-full p-5 flex flex-col gap-4 shadow-2xl">
              <div className="flex items-center justify-between border-b border-border pb-3">
                <div className="flex items-center gap-2">
                  <Bell className="w-4 h-4" style={{ color: brandColor }} />
                  <h3 className="text-sm font-bold text-foreground m-0">{dwTr('notificationsTitle')}</h3>
                </div>
                <button type="button" onClick={() => setIsBellDrawerOpen(false)} className="p-1.5 rounded-lg hover:bg-muted">
                  <X className="w-4 h-4" />
                </button>
              </div>
              <div className="flex-1 overflow-y-auto space-y-2.5">
                {notifications.length === 0 ? (
                  <p className="text-xs text-muted-foreground text-center py-8">{dwTr('noNotificationsYet')}</p>
                ) : (
                  notifications.map((n) => (
                    <div key={n.id} className="rounded-xl border border-border bg-muted/30 p-3 space-y-1">
                      <p className="text-xs font-bold text-foreground m-0">{n.title}</p>
                      <p className="text-xs text-muted-foreground m-0">
                        {n.body === 'TEST_LOYALTY_NOTIFICATION'
                          ? dwTr('testNotificationBody').replace('{storeName}', portal.storeName)
                          : n.body}
                      </p>
                      <p className="text-[10px] font-mono text-muted-foreground m-0">
                        {formatLatinDate(n.createdAt, lang)}
                      </p>
                    </div>
                  ))
                )}
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}

      {/* Cancel Voucher Confirmation Modal */}
      {cancelTarget && (
        <ModalBackdropPortal>
          <div className="fixed inset-0 z-50 bg-black/50 flex items-center justify-center p-4">
            <div dir={isAr ? 'rtl' : 'ltr'} className="bg-card border border-border rounded-2xl max-w-sm w-full p-5 space-y-4 shadow-xl">
              <h3 className="text-sm font-bold text-foreground m-0">{dwTr('confirmCancelTitle')}</h3>
              <p className="text-xs text-muted-foreground m-0">{cancelTarget.voucherCode}</p>
              <div className="flex justify-end gap-2">
                <button
                  type="button"
                  onClick={() => setCancelTarget(null)}
                  className="px-3.5 py-2 rounded-xl border border-border text-xs font-semibold"
                >
                  {dwTr('keepVoucher')}
                </button>
                <button
                  type="button"
                  disabled={isProcessing}
                  onClick={handleConfirmCancelVoucher}
                  className="px-4 py-2 rounded-xl bg-red-600 text-xs font-bold text-white"
                >
                  {dwTr('confirmCancel')}
                </button>
              </div>
            </div>
          </div>
        </ModalBackdropPortal>
      )}
    </div>
  );
}
