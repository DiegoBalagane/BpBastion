import { setAccessToken, getExpiresAt } from './tokenStore';

/*
 * Session lifecycle (ADR 0016): the refresh token is an HttpOnly cookie the script can never read. This module
 * exchanges it for a short-lived access token that is kept in memory only.
 * It deliberately uses plain fetch (not the openapi client) to avoid a circular import with the 401 middleware.
 */

type Listener = (authenticated: boolean) => void;

const listeners = new Set<Listener>();
let inFlight: Promise<boolean> | null = null;
let timer: number | undefined;

export function onSessionChange(listener: Listener): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function emit(authenticated: boolean): void {
  listeners.forEach((l) => l(authenticated));
}

interface TokenResponse {
  accessToken: string;
  expiresAt: string;
}

/** Stores a token received from login/refresh and schedules the next silent refresh. */
export function startSession(tokens: TokenResponse): void {
  setAccessToken(tokens.accessToken, tokens.expiresAt);
  schedule();
  emit(true);
}

export function endSession(): void {
  setAccessToken(null);
  window.clearTimeout(timer);
  emit(false);
}

function schedule(): void {
  window.clearTimeout(timer);
  const delay = Math.max(getExpiresAt() - Date.now() - 60_000, 5_000);
  timer = window.setTimeout(() => void refreshSession(), delay);
}

async function doRefresh(): Promise<boolean> {
  try {
    const res = await fetch('/api/auth/refresh', { method: 'POST', headers: { 'X-BP-CSRF': '1' } });
    if (!res.ok) {
      endSession();
      return false;
    }
    startSession((await res.json()) as TokenResponse);
    return true;
  } catch {
    return false; // network blip: keep the current token, the timer or the next 401 retries
  }
}

/**
 * Single-flight refresh. The Web Lock serialises tabs: refresh tokens rotate and a replay revokes the whole
 * family, so two tabs must never send the same cookie at once.
 */
export function refreshSession(): Promise<boolean> {
  inFlight ??= (async () => {
    try {
      return 'locks' in navigator
        ? await navigator.locks.request('bp-refresh', doRefresh)
        : await doRefresh();
    } finally {
      inFlight = null;
    }
  })();
  return inFlight;
}

export async function logout(): Promise<void> {
  try {
    await fetch('/api/auth/logout', { method: 'POST', headers: { 'X-BP-CSRF': '1' } });
  } finally {
    endSession();
  }
}
