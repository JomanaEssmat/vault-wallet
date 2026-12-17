import { ApiError, type ProblemDetails } from './errors';

export interface User {
  id: string;
  email: string;
  createdAt: string;
}

export interface Wallet {
  id: string;
  currency: string;
  balance: number;
  createdAt: string;
  updatedAt: string;
}

export interface TransferResult {
  transactionId: string;
  fromWalletId: string;
  recipientEmail: string;
  currency: string;
  amount: number;
  balanceAfter: number;
  note: string | null;
  createdAt: string;
}

export type EntryType = 'opening_balance' | 'deposit' | 'transfer_in' | 'transfer_out';

export interface LedgerEntry {
  id: string;
  transactionId: string;
  type: EntryType;
  amount: number;
  balanceAfter: number;
  counterparty: string | null;
  note: string | null;
  createdAt: string;
}

/**
 * One key per user action. Create it when the user clicks, and reuse it if that same action is
 * retried: the server then returns the first result instead of moving the money again.
 */
export const newIdempotencyKey = (): string => crypto.randomUUID();

interface AuthTokens {
  accessToken: string;
  expiresIn: number;
}

/**
 * Token handling, the security-relevant part of the frontend:
 *  - The access token lives only in this module's memory. Never localStorage, which any XSS can read.
 *  - The refresh token is an HttpOnly cookie. JavaScript can't read it at all; the browser
 *    attaches it to /api/v1/auth/* requests on its own.
 *  - A page reload loses the access token, so the app calls /refresh once on start to get a new one.
 */
let accessToken: string | null = null;
let refreshInFlight: Promise<boolean> | null = null;
let onSessionExpired: () => void = () => {};

export function setSessionExpiredHandler(handler: () => void): void {
  onSessionExpired = handler;
}

async function send(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set('Content-Type', 'application/json');
  headers.set('X-Vault-Client', 'web'); // ask for cookie mode; also blocks cross-site form posts (CSRF)
  if (accessToken) headers.set('Authorization', `Bearer ${accessToken}`);
  return fetch(path, { ...init, headers, credentials: 'same-origin' });
}

async function toApiError(response: Response): Promise<ApiError> {
  let problem: ProblemDetails = {};
  try {
    problem = (await response.json()) as ProblemDetails;
  } catch {
    // Not JSON (e.g. a proxy error page): fall back to the status code alone.
  }
  const retryAfter = Number(response.headers.get('Retry-After')) || undefined;
  return new ApiError(response.status, problem, retryAfter);
}

/**
 * Gets a new access token using the refresh cookie.
 *
 * Single-flight: if several requests get a 401 at once, or React StrictMode runs the startup
 * effect twice, they all share ONE refresh call. Two parallel refreshes would present the same
 * refresh token twice, and the server would rightly treat that as token theft and end the session.
 */
export function refreshSession(): Promise<boolean> {
  refreshInFlight ??= (async () => {
    try {
      const response = await send('/api/v1/auth/refresh', { method: 'POST', body: '{}' });
      if (!response.ok) {
        accessToken = null;
        return false;
      }
      accessToken = ((await response.json()) as AuthTokens).accessToken;
      return true;
    } catch {
      accessToken = null;
      return false;
    } finally {
      refreshInFlight = null;
    }
  })();
  return refreshInFlight;
}

/** Calls the API. On 401 it refreshes the session once and retries, so token expiry is invisible to users. */
async function request<T>(path: string, init: RequestInit = {}, { authRetry = true } = {}): Promise<T> {
  let response = await send(path, init);

  if (response.status === 401 && authRetry) {
    if (await refreshSession()) {
      response = await send(path, init);
    } else {
      onSessionExpired();
    }
  }

  if (!response.ok) throw await toApiError(response);
  return (response.status === 204 ? undefined : await response.json()) as T;
}

const post = (body: unknown, idempotencyKey?: string): RequestInit => ({
  method: 'POST',
  body: JSON.stringify(body),
  headers: idempotencyKey ? { 'Idempotency-Key': idempotencyKey } : undefined,
});

export const api = {
  register: (email: string, password: string) =>
    request<User>('/api/v1/auth/register', post({ email, password }), { authRetry: false }),

  login: async (email: string, password: string): Promise<void> => {
    const tokens = await request<AuthTokens>('/api/v1/auth/login', post({ email, password }), { authRetry: false });
    accessToken = tokens.accessToken;
  },

  logout: async (): Promise<void> => {
    try {
      await request<void>('/api/v1/auth/logout', post({}), { authRetry: false });
    } finally {
      accessToken = null;
    }
  },

  me: () => request<User>('/api/v1/me'),

  listWallets: () => request<Wallet[]>('/api/v1/wallets'),

  openWallet: (currency: string) => request<Wallet>('/api/v1/wallets', post({ currency })),

  deposit: (walletId: string, amount: number, idempotencyKey: string) =>
    request<Wallet>(`/api/v1/wallets/${encodeURIComponent(walletId)}/deposits`, post({ amount }, idempotencyKey)),

  transfer: (fromWalletId: string, toEmail: string, amount: number, note: string, idempotencyKey: string) =>
    request<TransferResult>('/api/v1/transfers', post({ fromWalletId, toEmail, amount, note: note || null }, idempotencyKey)),

  history: (walletId: string) =>
    request<LedgerEntry[]>(`/api/v1/wallets/${encodeURIComponent(walletId)}/transactions?limit=20`),
};
