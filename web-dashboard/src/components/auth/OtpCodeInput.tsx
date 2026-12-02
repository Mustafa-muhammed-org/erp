import React, { useRef } from 'react';
import { toLatinDigits } from '../../lib/formatters';

interface OtpCodeInputProps {
  value: string;
  onChange: (nextCode: string) => void;
  disabled?: boolean;
  hasError?: boolean;
  idPrefix?: string;
}

const DIGIT_SLOTS = [0, 1, 2, 3, 4, 5] as const;

export default function OtpCodeInput({
  value,
  onChange,
  disabled = false,
  hasError = false,
  idPrefix = 'otp-digit'
}: OtpCodeInputProps) {
  const inputRefs = useRef<Array<HTMLInputElement | null>>([]);
  const normalized = toLatinDigits(value).replace(/\D/g, '').slice(0, 6);
  const digits = DIGIT_SLOTS.map(idx => normalized[idx] ?? '');

  const focusIndex = (idx: number) => {
    const clamped = Math.max(0, Math.min(5, idx));
    inputRefs.current[clamped]?.focus();
    inputRefs.current[clamped]?.select();
  };

  const handleDigitChange = (index: number, raw: string) => {
    const clean = toLatinDigits(raw).replace(/\D/g, '');
    if (!clean) {
      const next = [...digits];
      next[index] = '';
      onChange(next.join(''));
      return;
    }

    if (clean.length > 1) {
      const next = [...digits];
      for (let offset = 0; offset < clean.length && index + offset < 6; offset += 1) {
        next[index + offset] = clean[offset];
      }
      onChange(next.join(''));
      focusIndex(Math.min(5, index + clean.length));
      return;
    }

    const next = [...digits];
    next[index] = clean;
    onChange(next.join(''));
    if (index < 5) {
      focusIndex(index + 1);
    }
  };

  const handleKeyDown = (index: number, e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Backspace') {
      if (!digits[index] && index > 0) {
        e.preventDefault();
        const next = [...digits];
        next[index - 1] = '';
        onChange(next.join(''));
        focusIndex(index - 1);
      }
    } else if (e.key === 'ArrowLeft') {
      e.preventDefault();
      focusIndex(index - 1);
    } else if (e.key === 'ArrowRight') {
      e.preventDefault();
      focusIndex(index + 1);
    }
  };

  const handlePaste = (e: React.ClipboardEvent<HTMLInputElement>) => {
    const pasted = toLatinDigits(e.clipboardData.getData('text')).replace(/\D/g, '').slice(0, 6);
    if (!pasted) return;
    e.preventDefault();
    onChange(pasted);
    focusIndex(Math.min(5, pasted.length));
  };

  return (
    <div
      dir="ltr"
      className="grid grid-cols-6 gap-2 sm:gap-2.5 w-full"
    >
      {DIGIT_SLOTS.map(idx => (
        <input
          key={idx}
          id={`${idPrefix}-${idx}`}
          ref={el => {
            inputRefs.current[idx] = el;
          }}
          type="text"
          inputMode="numeric"
          pattern="[0-9]*"
          autoComplete={idx === 0 ? 'one-time-code' : 'off'}
          maxLength={6}
          disabled={disabled}
          value={digits[idx]}
          onChange={e => handleDigitChange(idx, e.target.value)}
          onKeyDown={e => handleKeyDown(idx, e)}
          onPaste={handlePaste}
          aria-label={`OTP digit ${idx + 1}`}
          className={[
            'h-12 w-full rounded-xl border bg-zinc-950/80 text-center text-lg font-bold tracking-wider text-zinc-100 outline-none transition-all',
            hasError
              ? 'border-rose-500/80 focus:border-rose-400 focus:ring-2 focus:ring-rose-500/30'
              : 'border-zinc-700/80 focus:border-primary focus:ring-2 focus:ring-primary/30',
            disabled ? 'opacity-60 cursor-not-allowed' : ''
          ].join(' ')}
        />
      ))}
    </div>
  );
}
