/**
 * The access token lives only in this module's memory: never in localStorage, sessionStorage, cookies or the DOM.
 * A page reload drops it; the HttpOnly refresh cookie restores the session (see session.ts).
 */
let accessToken: string | null = null;
let expiresAt = 0;

export function setAccessToken(token: string | null, expiresAtIso?: string): void {
  accessToken = token;
  expiresAt = token && expiresAtIso ? Date.parse(expiresAtIso) : 0;
}

export function getAccessToken(): string | null {
  return accessToken;
}

export function getExpiresAt(): number {
  return expiresAt;
}
