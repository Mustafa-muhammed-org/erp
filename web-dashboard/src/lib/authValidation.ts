import { toLatinDigits } from './formatters';
import { getTranslation } from './i18n';

export const PRACTICAL_MIN_PASSWORD_LENGTH = 6;
export const PRACTICAL_USERNAME_REGEX = /^[\u0600-\u06FFa-zA-Z0-9._@+\-\s]{2,100}$/;

export function normalizePracticalUsername(raw: string): string {
  return toLatinDigits(raw).replace(/\s+/g, ' ').trim();
}

export function normalizePracticalPassword(raw: string): string {
  return toLatinDigits(raw).trim();
}

export function isValidPracticalUsername(raw: string): boolean {
  const normalized = normalizePracticalUsername(raw);
  return PRACTICAL_USERNAME_REGEX.test(normalized);
}

export interface ApiErrorPayload {
  errorCode?: string;
  message?: string;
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
  let rawMessage = '';

  if (typeof errorOrPayload === 'string') {
    code = errorOrPayload.trim() || fallbackCode;
  } else if (errorOrPayload && typeof errorOrPayload === 'object') {
    const obj = errorOrPayload as ApiErrorPayload;
    code = String(obj.errorCode || obj.message || fallbackCode).trim();
    rawMessage = typeof obj.message === 'string' ? obj.message : '';
    if (obj.details && typeof obj.details.minLength === 'number') {
      minLength = obj.details.minLength;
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
      return translated.replace(/\{minLength\}/g, String(minLength));
    }
  }

  if (rawMessage && !rawMessage.startsWith('ERR_')) {
    return rawMessage;
  }

  return getTranslation(lang, `auth.errors.${fallbackCode}`, getTranslation(lang, 'auth.errors.ERR_UNKNOWN'));
}
