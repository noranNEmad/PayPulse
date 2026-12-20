import type {
  Account,
  DashboardStats,
  LedgerTransaction,
  Merchant,
  PagedResult,
  Payment,
  PaymobCheckoutResponse,
  PaymobConfigStatus,
  PaymobWebhookResult,
  RlsStatus,
} from './types';

const API_BASE = (import.meta.env.VITE_API_URL as string | undefined)?.replace(/\/$/, '') || '/api';

let activeMerchantApiKey: string | null = null;

export function setTenantApiKey(apiKey: string | null) {
  activeMerchantApiKey = apiKey;
}

function buildHeaders(extra: Record<string, string> = {}): Record<string, string> {
  const headers: Record<string, string> = { ...extra };
  if (activeMerchantApiKey) {
    headers['X-Merchant-Api-Key'] = activeMerchantApiKey;
  }
  return headers;
}

async function handleJson<T>(res: Response): Promise<T> {
  if (!res.ok) {
    const err = await res.json().catch(() => ({ message: res.statusText }));
    throw new Error(err.message || `HTTP ${res.status}`);
  }
  return res.json();
}

export const paypulseApi = {
  getStats: () => fetch(`${API_BASE}/dashboard/stats`, { headers: buildHeaders() }).then(handleJson<DashboardStats>),
  getMerchants: () => fetch(`${API_BASE}/merchants`, { headers: buildHeaders() }).then(handleJson<Merchant[]>),
  getPayments: (page = 1, pageSize = 8, status?: string) => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (status) params.set('status', status);
    return fetch(`${API_BASE}/payments?${params.toString()}`, { headers: buildHeaders() }).then(
      handleJson<PagedResult<Payment>>
    );
  },
  getAccounts: () => fetch(`${API_BASE}/ledger/accounts`, { headers: buildHeaders() }).then(handleJson<Account[]>),
  getLedgerTransactions: (page = 1, pageSize = 6) => {
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    return fetch(`${API_BASE}/ledger/transactions?${params.toString()}`, { headers: buildHeaders() }).then(
      handleJson<PagedResult<LedgerTransaction>>
    );
  },
  getRlsStatus: () => fetch(`${API_BASE}/security/rls-status`, { headers: buildHeaders() }).then(handleJson<RlsStatus>),

  createMerchant: (payload: { businessName: string; email: string; defaultCurrency: string }) =>
    fetch(`${API_BASE}/merchants`, {
      method: 'POST',
      headers: buildHeaders({ 'Content-Type': 'application/json' }),
      body: JSON.stringify(payload),
    }).then(handleJson<Merchant>),

  processPayment: async (
    payload: {
      merchantId: string;
      amount: number;
      currency: string;
      customerEmail: string;
      customerName?: string;
      description?: string;
      method: string;
    },
    idempotencyKey: string
  ): Promise<{ payment: Payment; replayed: boolean; key: string }> => {
    const res = await fetch(`${API_BASE}/payments`, {
      method: 'POST',
      headers: buildHeaders({
        'Content-Type': 'application/json',
        'Idempotency-Key': idempotencyKey,
      }),
      body: JSON.stringify({ ...payload, idempotencyKey }),
    });
    const replayed = res.headers.get('X-Idempotency-Replayed') === 'true';
    const payment = await handleJson<Payment>(res);
    return { payment, replayed, key: idempotencyKey };
  },

  refundPayment: (paymentId: string) =>
    fetch(`${API_BASE}/payments/${paymentId}/refund`, {
      method: 'POST',
      headers: buildHeaders(),
    }).then(handleJson<Payment>),

  getPaymobConfig: () =>
    fetch(`${API_BASE}/payments/paymob/config`, { headers: buildHeaders() }).then(handleJson<PaymobConfigStatus>),

  initiatePaymobCheckout: (
    payload: {
      merchantId: string;
      amount: number;
      currency: string;
      customerEmail: string;
      firstName: string;
      lastName: string;
      phoneNumber: string;
      description?: string;
      useMobileWallet: boolean;
    },
    idempotencyKey: string
  ) =>
    fetch(`${API_BASE}/payments/paymob/checkout`, {
      method: 'POST',
      headers: buildHeaders({
        'Content-Type': 'application/json',
        'Idempotency-Key': idempotencyKey,
      }),
      body: JSON.stringify({ ...payload, idempotencyKey }),
    }).then(handleJson<PaymobCheckoutResponse>),

  simulatePaymobWebhook: (paymentId: string, succeed: boolean) =>
    fetch(`${API_BASE}/payments/paymob/${paymentId}/simulate-webhook`, {
      method: 'POST',
      headers: buildHeaders({ 'Content-Type': 'application/json' }),
      body: JSON.stringify({ succeed }),
    }).then(handleJson<PaymobWebhookResult>),
};
