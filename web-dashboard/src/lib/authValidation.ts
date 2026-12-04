import { toLatinDigits } from './formatters';
import { getTranslation } from './i18n';

export const PRACTICAL_MIN_PASSWORD_LENGTH = 6;
export const STRONG_MIN_PASSWORD_LENGTH = 8;
export const PRACTICAL_USERNAME_REGEX = /^[\u0600-\u06FFa-zA-Z0-9._@+\-\s]{2,100}$/;

export function normalizePracticalUsername(raw: string): string {
  return toLatinDigits(raw).replace(/\s+/g, ' ').trim();
}

export function normalizePracticalPassword(raw: string): string {
  return toLatinDigits(raw).trim();
}

export function isStrongPracticalPassword(raw: string): boolean {
  const normalized = normalizePracticalPassword(raw);
  if (normalized.length < STRONG_MIN_PASSWORD_LENGTH) return false;
  return /[a-zA-Z\u0600-\u06FF]/.test(normalized) && /[0-9]/.test(normalized);
}

export function isValidPracticalUsername(raw: string): boolean {
  const normalized = normalizePracticalUsername(raw);
  return PRACTICAL_USERNAME_REGEX.test(normalized);
}

export interface ApiErrorPayload {
  errorCode?: string;
  message?: string;
  retryAfterSeconds?: number;
  remainingAttempts?: number;
  details?: {
    minLength?: number;
    [key: string]: unknown;
  };
}

export function resolveAuthErrorMessage(
  errorOrPayload: unknown,
  lang: 'ar' | 'en' = 'ar',
  fallbackCode: string = 'ERR_UNKNOWN'
): string {
  let code = fallbackCode;
  let minLength = PRACTICAL_MIN_PASSWORD_LENGTH;
  let retryAfterSeconds = 60;
  let remainingAttempts: number | undefined;
  let rawMessage = '';

  if (typeof errorOrPayload === 'string') {
    code = errorOrPayload.trim() || fallbackCode;
  } else if (errorOrPayload && typeof errorOrPayload === 'object') {
    const obj = errorOrPayload as ApiErrorPayload;
    code = String(obj.errorCode || obj.message || fallbackCode).trim();
    rawMessage = typeof obj.message === 'string' ? obj.message : '';
    if (obj.details && typeof obj.details.minLength === 'number') {
      minLength = obj.details.minLength;
    } else if (code === 'ERR_PASSWORD_TOO_WEAK') {
      minLength = STRONG_MIN_PASSWORD_LENGTH;
    }
    if (typeof obj.retryAfterSeconds === 'number' && obj.retryAfterSeconds > 0) {
      retryAfterSeconds = obj.retryAfterSeconds;
    }
    if (typeof obj.remainingAttempts === 'number') {
      remainingAttempts = obj.remainingAttempts;
    }
  }

  const candidateKeys = [
    `superAdmin.errors.${code}`,
    `auth.errors.${code}`,
    `errors.ERR.AUTH.${code}`,
    `errors.ERR.STAFF.${code}`,
    `errors.ERR.COMMON.${code}`
  ];

  for (const key of candidateKeys) {
    const translated = getTranslation(lang, key, '');
    if (translated && translated !== key) {
      let result = translated
        .replace(/\{minLength\}/g, String(minLength))
        .replace(/\{seconds\}/g, String(retryAfterSeconds));
      if (typeof remainingAttempts === 'number' && code === 'ERR_OTP_INVALID') {
        const attemptsSuffix = getTranslation(lang, 'auth.otp.remainingAttempts', '')
          .replace(/\{count\}/g, String(remainingAttempts));
        if (attemptsSuffix) {
          result = `${result} (${attemptsSuffix})`;
        }
      }
      return result;
    }
  }

  if (rawMessage && !rawMessage.startsWith('ERR_')) {
    return rawMessage;
  }

  return getTranslation(lang, `auth.errors.${fallbackCode}`, getTranslation(lang, 'auth.errors.ERR_UNKNOWN'));
}
