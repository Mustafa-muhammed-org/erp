import React, { useEffect, useRef, useState } from 'react';
import { toLatinDigits } from '../../../lib/formatters';

interface NumericDraftInputProps {
  value: number;
  min: number;
  max: number;
  step?: number;
  integerOnly?: boolean;
  onCommit: (nextValue: number) => void;
  onReject?: () => void;
  className?: string;
}

/**
 * Controlled numeric input that keeps raw text state while focused so users can
 * clear or retype multi-digit/decimal values freely without immediate clamping.
 */
export const NumericDraftInput: React.FC<NumericDraftInputProps> = ({
  value,
  min,
  max,
  step = 1,
  integerOnly = true,
  onCommit,
  onReject,
  className = ''
}) => {
  const [text, setText] = useState<string>(() => String(value));
  const [isFocused, setIsFocused] = useState(false);
  const lastAttemptedRef = useRef<number | null>(null);
  const skipNextBlurRef = useRef(false);

  useEffect(() => {
    if (!isFocused) {
      setText(String(value));
      lastAttemptedRef.current = null;
    }
  }, [value, isFocused]);

  const isValidNumber = (parsed: number): boolean => {
    if (!Number.isFinite(parsed)) return false;
    if (integerOnly && !Number.isInteger(parsed)) return false;
    return parsed >= min && parsed <= max;
  };

  const handleChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const normalized = toLatinDigits(e.target.value);
    const pattern = integerOnly ? /^\d*$/ : /^\d*\.?\d*$/;
    if (!pattern.test(normalized)) return;

    setText(normalized);

    if (normalized === '' || normalized.endsWith('.')) {
      lastAttemptedRef.current = null;
      return;
    }

    const parsed = Number(normalized);
    if (isValidNumber(parsed)) {
      lastAttemptedRef.current = parsed;
      if (parsed !== value) {
        onCommit(parsed);
      }
    } else {
      lastAttemptedRef.current = null;
    }
  };

  const finalizeDraft = () => {
    const trimmed = text.trim();
    if (trimmed === '') {
      setText(String(value));
      lastAttemptedRef.current = null;
      return;
    }

    const parsed = Number(trimmed);
    if (!isValidNumber(parsed)) {
      setText(String(value));
      lastAttemptedRef.current = null;
      onReject?.();
      return;
    }

    if (parsed !== value && parsed !== lastAttemptedRef.current) {
      lastAttemptedRef.current = parsed;
      onCommit(parsed);
    } else {
      setText(String(value));
    }
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Enter') {
      e.currentTarget.blur();
      return;
    }
    if (e.key === 'Escape') {
      skipNextBlurRef.current = true;
      setText(String(value));
      lastAttemptedRef.current = null;
      e.currentTarget.blur();
      return;
    }
    if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
      e.preventDefault();
      const base = Number.isFinite(Number(text)) && text.trim() !== '' ? Number(text) : value;
      const delta = e.key === 'ArrowUp' ? step : -step;
      const next = Number((base + delta).toFixed(4));
      if (isValidNumber(next)) {
        lastAttemptedRef.current = next;
        setText(String(next));
        if (next !== value) {
          onCommit(next);
        }
      }
    }
  };

  return (
    <input
      type="text"
      inputMode={integerOnly ? 'numeric' : 'decimal'}
      dir="ltr"
      value={text}
      onFocus={() => {
        setIsFocused(true);
        skipNextBlurRef.current = false;
        lastAttemptedRef.current = null;
      }}
      onBlur={() => {
        setIsFocused(false);
        if (skipNextBlurRef.current) {
          skipNextBlurRef.current = false;
          return;
        }
        finalizeDraft();
      }}
      onChange={handleChange}
      onKeyDown={handleKeyDown}
      className={className}
    />
  );
};
