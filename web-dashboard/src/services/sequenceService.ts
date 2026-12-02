import { getStoredJwtToken } from '../lib/api-client';
import { toLatinDigits } from '../lib/formatters';

export interface SequencePreviews {
  Product?: string;
  Invoice?: string;
  SalesReturn?: string;
  Customer?: string;
  LoyaltyCard?: string;
  ReceiptVoucher?: string;
  PaymentVoucher?: string;
  Warehouse?: string;
  Branch?: string;
  StockTransfer?: string;
}

/**
 * Fetches read-only next sequence previews for UI badges (does NOT increment counters).
 */
export async function fetchNextSequencePreviews(): Promise<SequencePreviews> {
  const token = getStoredJwtToken();
  if (!token) return {};

  const res = await fetch('/api/sequences/preview', {
    headers: {
      Authorization: `Bearer ${token}`,
    },
  });

  if (!res.ok) {
    return {};
  }

  const json = await res.json().catch(() => null);
  const raw: Record<string, unknown> | null =
    json?.data && typeof json.data === 'object' ? json.data : null;

  if (!raw) return {};

  const sanitized: Record<string, string> = {};
  for (const [k, v] of Object.entries(raw)) {
    if (typeof v === 'string' && v.trim()) {
      sanitized[k] = toLatinDigits(v.trim());
    }
  }
  return sanitized as SequencePreviews;
}
