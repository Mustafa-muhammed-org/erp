import React, { useState } from 'react';
import { Check, Copy, Download, Palette, Printer, QrCode, Smartphone, Sparkles, Upload } from '@/components/shared/icons';
import QrCodeSvg from './QrCodeSvg';
import { getTranslation } from '../lib/i18n';
import { LoyaltySettingsConfig } from '../services/storageService';
import { formatLatinNumber } from '../lib/formatters';

interface LoyaltyWhiteLabelBrandingPanelProps {
  lang: 'ar' | 'en';
  storeName: string;
  loyaltyForm: LoyaltySettingsConfig;
  onChange: (updater: (prev: LoyaltySettingsConfig) => LoyaltySettingsConfig) => void;
}

const BRAND_PRESETS = ['#2563EB', '#059669', '#D97706', '#DC2626', '#7C3AED', '#0F172A'];

export default function LoyaltyWhiteLabelBrandingPanel({
  lang,
  storeName,
  loyaltyForm,
  onChange
}: LoyaltyWhiteLabelBrandingPanelProps) {
  const isAr = lang === 'ar';
  const wlTr = (key: string) => getTranslation(lang, `ui.loyalty.whiteLabel.${key}`);
  const [copied, setCopied] = useState(false);

  const effectiveSlug = (loyaltyForm.publicSlug || 'store-loyalty').trim().toLowerCase();
  const effectiveAppName = (loyaltyForm.appDisplayName || storeName || 'Loyalty').slice(0, 14);
  const brandColor = loyaltyForm.brandColorHex || '#2563EB';
  const origin = typeof window !== 'undefined' ? window.location.origin : '';
  const portalUrl = `${origin}/l/${encodeURIComponent(effectiveSlug)}`;

  const handleCopyLink = async () => {
    try {
      await navigator.clipboard.writeText(portalUrl);
      setCopied(true);
      setTimeout(() => setCopied(false), 2500);
    } catch {
      // Clipboard blocked in non-HTTPS contexts
    }
  };

  const handleLogoUpload = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const reader = new FileReader();
    reader.onload = () => {
      if (typeof reader.result === 'string') {
        onChange(prev => ({ ...prev, logoUrl: reader.result as string }));
      }
    };
    reader.readAsDataURL(file);
  };

  const handlePrintPoster = () => {
    if (typeof window === 'undefined') return;
    const posterEl = document.getElementById('loyalty-qr-poster-print-area');
    if (!posterEl) return;

    const win = window.open('', '_blank', 'width=680,height=900');
    if (!win) return;

    const safeTitle = effectiveAppName.replace(/</g, '&lt;').replace(/>/g, '&gt;');
    win.document.write(`<!doctype html>
<html dir="${isAr ? 'rtl' : 'ltr'}" lang="${lang}">
<head>
  <meta charset="utf-8" />
  <title>${safeTitle} - QR</title>
  <style>
    body { margin: 0; padding: 32px; font-family: system-ui, -apple-system, sans-serif; background: #f8fafc; display: flex; justify-content: center; }
    .poster { width: 420px; background: #fff; border-radius: 28px; overflow: hidden; border: 2px solid ${brandColor}; box-shadow: 0 12px 36px rgba(0,0,0,0.08); text-align: center; }
    .hdr { background: ${brandColor}; color: #fff; padding: 28px 24px; }
    .hdr h1 { margin: 0; font-size: 26px; font-weight: 800; }
    .hdr p { margin: 8px 0 0; font-size: 14px; opacity: 0.92; }
    .body { padding: 28px 24px; }
    .qr-box { display: inline-block; padding: 16px; border-radius: 20px; border: 2px dashed ${brandColor}66; background: #fff; }
    .cta { margin-top: 18px; font-size: 16px; font-weight: 700; color: #0f172a; }
    .url { margin-top: 8px; font-size: 12px; color: #64748b; font-family: monospace; direction: ltr; word-break: break-all; }
    @media print { body { background: #fff; padding: 0; } .poster { box-shadow: none; } }
  </style>
</head>
<body>
  <div class="poster">
    <div class="hdr">
      <h1>${safeTitle}</h1>
      <p>${wlTr('posterSubtitle')}</p>
    </div>
    <div class="body">
      <div class="qr-box">${posterEl.querySelector('svg')?.outerHTML || ''}</div>
      <div class="cta">${wlTr('posterHeadline')}</div>
      <div class="url">${portalUrl}</div>
    </div>
  </div>
  <script>window.onload = function() { window.print(); };</script>
</body>
</html>`);
    win.document.close();
  };

  const initialChar = effectiveAppName.trim().charAt(0).toUpperCase() || '★';

  return (
    <div className="rounded-2xl border border-border bg-card p-5 space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border pb-3">
        <div className="flex items-center gap-2.5">
          <div
            className="w-9 h-9 rounded-xl flex items-center justify-center text-white shadow-sm"
            style={{ backgroundColor: brandColor }}
          >
            <Smartphone className="w-4 h-4" />
          </div>
          <div>
            <h3 className="text-sm font-bold text-foreground m-0">{wlTr('settingsSectionTitle')}</h3>
            <p className="text-xs text-muted-foreground m-0">{wlTr('settingsSectionDesc')}</p>
          </div>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={handleCopyLink}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-xl border border-border bg-background hover:bg-muted text-xs font-semibold"
          >
            {copied ? <Check className="w-3.5 h-3.5 text-emerald-600" /> : <Copy className="w-3.5 h-3.5" />}
            <span>{copied ? wlTr('linkCopied') : wlTr('copyCustomerLink')}</span>
          </button>
          <button
            type="button"
            onClick={handlePrintPoster}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-xl text-xs font-bold text-white shadow-sm"
            style={{ backgroundColor: brandColor }}
          >
            <Printer className="w-3.5 h-3.5" />
            <span>{wlTr('downloadQrPoster')}</span>
          </button>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-5 items-start">
        {/* Branding Form */}
        <div className="lg:col-span-7 space-y-4">
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label className="block text-xs font-semibold text-foreground mb-1">
                {wlTr('appDisplayNameLabel')}
              </label>
              <input
                type="text"
                maxLength={14}
                value={loyaltyForm.appDisplayName ?? ''}
                placeholder={storeName.slice(0, 14)}
                onChange={(e) => onChange(prev => ({ ...prev, appDisplayName: e.target.value.slice(0, 14) }))}
                className="w-full px-3 py-2 rounded-xl border border-border bg-background text-sm focus:outline-none focus:ring-2 focus:ring-primary/30"
              />
              <span className="text-[11px] text-muted-foreground font-mono">
                {formatLatinNumber((loyaltyForm.appDisplayName ?? '').length)} / 14
              </span>
            </div>

            <div>
              <label className="block text-xs font-semibold text-foreground mb-1">
                {wlTr('publicSlugLabel')}
              </label>
              <input
                type="text"
                dir="ltr"
                value={loyaltyForm.publicSlug ?? ''}
                placeholder="my-store"
                onChange={(e) =>
                  onChange(prev => ({
                    ...prev,
                    publicSlug: e.target.value.toLowerCase().replace(/[^a-z0-9-]/g, '-')
                  }))
                }
                className="w-full px-3 py-2 rounded-xl border border-border bg-background text-sm font-mono focus:outline-none focus:ring-2 focus:ring-primary/30"
              />
              <span className="text-[11px] text-muted-foreground font-mono truncate block" dir="ltr">
                /l/{effectiveSlug}
              </span>
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label className="block text-xs font-semibold text-foreground mb-1 flex items-center gap-1.5">
                <Palette className="w-3.5 h-3.5 text-muted-foreground" />
                <span>{wlTr('brandColorLabel')}</span>
              </label>
              <div className="flex items-center gap-2">
                <input
                  type="color"
                  value={brandColor}
                  onChange={(e) => onChange(prev => ({ ...prev, brandColorHex: e.target.value.toUpperCase() }))}
                  className="w-10 h-9 rounded-lg border border-border cursor-pointer bg-transparent p-0.5"
                />
                <input
                  type="text"
                  dir="ltr"
                  maxLength={7}
                  value={brandColor}
                  onChange={(e) => onChange(prev => ({ ...prev, brandColorHex: e.target.value }))}
                  className="w-28 px-2.5 py-1.5 rounded-xl border border-border bg-background text-xs font-mono uppercase"
                />
                <div className="flex items-center gap-1">
                  {BRAND_PRESETS.map((hex) => (
                    <button
                      key={hex}
                      type="button"
                      onClick={() => onChange(prev => ({ ...prev, brandColorHex: hex }))}
                      className="w-5 h-5 rounded-full border border-white/60 shadow-sm"
                      style={{ backgroundColor: hex }}
                      aria-label={hex}
                    />
                  ))}
                </div>
              </div>
            </div>

            <div>
              <label className="block text-xs font-semibold text-foreground mb-1 flex items-center gap-1.5">
                <Sparkles className="w-3.5 h-3.5 text-muted-foreground" />
                <span>{wlTr('welcomeBonusLabel')}</span>
              </label>
              <input
                type="number"
                min={0}
                step="1"
                value={loyaltyForm.welcomeBonusPoints ?? 10}
                onChange={(e) =>
                  onChange(prev => ({ ...prev, welcomeBonusPoints: Math.max(0, Math.floor(Number(e.target.value) || 0)) }))
                }
                className="w-full px-3 py-2 rounded-xl border border-border bg-background text-sm font-mono tabular-nums"
              />
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-3 pt-1">
            <label className="inline-flex items-center gap-1.5 px-3 py-2 rounded-xl border border-border bg-muted/40 hover:bg-muted text-xs font-semibold cursor-pointer">
              <Upload className="w-3.5 h-3.5" />
              <span>{wlTr('uploadLogoButton')}</span>
              <input type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={handleLogoUpload} />
            </label>
            {loyaltyForm.logoUrl && (
              <button
                type="button"
                onClick={() => onChange(prev => ({ ...prev, logoUrl: '' }))}
                className="text-xs text-muted-foreground hover:text-foreground underline"
              >
                {wlTr('useAutoMonogram')}
              </button>
            )}
          </div>

          {/* Printable QR Hidden/Inline Preview Card */}
          <div id="loyalty-qr-poster-print-area" className="rounded-xl border border-dashed border-border bg-muted/20 p-3 flex items-center gap-3">
            <div className="bg-white p-1.5 rounded-xl border border-border shrink-0">
              <QrCodeSvg value={portalUrl} size={64} />
            </div>
            <div className="min-w-0">
              <p className="text-xs font-bold text-foreground m-0 flex items-center gap-1">
                <QrCode className="w-3.5 h-3.5" style={{ color: brandColor }} />
                <span>{wlTr('posterHeadline')}</span>
              </p>
              <p className="text-[11px] font-mono text-muted-foreground truncate m-0 mt-0.5" dir="ltr">
                {portalUrl}
              </p>
            </div>
          </div>
        </div>

        {/* Live Phone Home Screen Preview */}
        <div className="lg:col-span-5 flex flex-col items-center">
          <p className="text-xs font-bold text-muted-foreground mb-2">{wlTr('phonePreviewTitle')}</p>
          <div className="w-56 rounded-[34px] border-4 border-slate-800 dark:border-slate-700 bg-gradient-to-b from-slate-900 via-slate-800 to-slate-900 p-4 shadow-xl text-white">
            {/* Notch */}
            <div className="w-20 h-3.5 bg-black rounded-full mx-auto mb-5" />

            {/* Home screen app grid */}
            <div className="grid grid-cols-3 gap-3.5 pb-6">
              {/* Store Branded App Icon */}
              <div className="flex flex-col items-center gap-1">
                <div
                  className="w-12 h-12 rounded-2xl flex items-center justify-center shadow-lg overflow-hidden border border-white/20"
                  style={{ backgroundColor: brandColor }}
                >
                  {loyaltyForm.logoUrl ? (
                    <img src={loyaltyForm.logoUrl} alt={effectiveAppName} className="w-full h-full object-cover" />
                  ) : (
                    <span className="text-lg font-black text-white">{initialChar}</span>
                  )}
                </div>
                <span className="text-[10px] font-medium text-white/95 text-center leading-tight line-clamp-1">
                  {effectiveAppName}
                </span>
              </div>

              {/* Subtle placeholder OS icons */}
              {[1, 2, 3, 4, 5].map((i) => (
                <div key={i} className="flex flex-col items-center gap-1 opacity-30">
                  <div className="w-12 h-12 rounded-2xl bg-white/20" />
                  <div className="w-8 h-1.5 rounded bg-white/20" />
                </div>
              ))}
            </div>

            {/* Dock */}
            <div className="mt-4 rounded-2xl bg-white/10 p-2 flex justify-around">
              {[1, 2, 3].map((d) => (
                <div key={d} className="w-8 h-8 rounded-xl bg-white/20" />
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
